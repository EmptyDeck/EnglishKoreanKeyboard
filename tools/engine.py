"""Platform-independent typing state machine (reference implementation).

The app feeds it what the user types; it answers with None ("let the key through")
or an Edit ("swallow the key and do this instead").
"""
from dataclasses import dataclass

from hangul import compose, syllables
from policy import decide, retro
from scorer import korean_norm

# Punctuation that ends a word and keeps the run going.
SOFT = " .,?!;:'\"()-~"   # an apostrophe inside a word stays part of it
# Ends the run: the text before it can no longer be safely edited.
HARD = "\n\t"
# Anything else (digits, @ / \ _ etc.) marks the token as code and protects it.
MAX_HISTORY = 6


@dataclass
class Edit:
    delete: int      # backspaces to send
    text: str        # text to type afterwards (includes the key that triggered it)
    mode: str        # input source to select: "en" or "ko"


@dataclass
class Word:
    keys: str        # Shift-based keys (Korean reading)
    latin: str       # what an English layout would print (Shift xor CapsLock)
    screen: str      # what is on screen for it
    mode: str
    sep: str = ""


class Engine:
    def __init__(self, model, exceptions=None):
        self.model = model
        self.exceptions = set(exceptions or ())  # korean_norm(keys) never to convert
        self.history = []
        self.reset()

    # ---- state -----------------------------------------------------------
    def reset(self):
        """Mouse click, caret movement, app switch, shortcut: forget everything."""
        self.history = []
        self._clear_word()
        self.undo = None

    def _clear_word(self):
        self.segments = []   # [[keys, latin], ...]; all but the last are committed
        self.composing = False
        self.word_mode = None
        self.tainted = False

    def _screen(self):
        if self.word_mode == "ko":
            return "".join(compose(k) for k, _ in self.segments)
        return "".join(latin for _, latin in self.segments)

    # ---- input -----------------------------------------------------------
    def letter(self, key, latin, mode):
        """key: a-z/A-Z by Shift. latin: char an English layout prints."""
        self.undo = None
        if self.word_mode not in (None, mode):   # user switched by hand mid-word
            self.reset()
        self.word_mode = mode
        if not self.composing or not self.segments:
            self.segments.append(["", ""])
            self.composing = True
        self.segments[-1][0] += key
        self.segments[-1][1] += latin
        return None

    def backspace(self):
        if self.undo:
            return self._apply_undo()
        if not self.segments:
            self.reset()
            return None
        keys, latin = self.segments[-1]
        if self.word_mode == "ko" and self.composing:
            keys, latin = keys[:-1], latin[:-1]
        elif self.word_mode == "ko":
            drop = syllables(keys)[-1][1]
            keys, latin = keys[:-drop], latin[:-drop]
        else:
            keys, latin = keys[:-1], latin[:-1]
        if keys:
            self.segments[-1] = [keys, latin]
        else:
            self.segments.pop()
            self.composing = False
        if not self.segments:
            tainted = self.tainted
            self._clear_word()
            self.tainted = tainted
        return None

    def boundary(self, ch, mode):
        """ch: the printable character, "\\n" or "\\t"."""
        self.undo = None
        if ch == "'" and self.segments and not self.tainted and self.word_mode == mode:
            self.segments.append(["'", "'"])
            self.composing = False
            return None
        if ch not in SOFT and ch not in HARD:
            self.tainted = True
            self.history = []
            return None
        if self.tainted:
            if ch == " " or ch in HARD:
                self.reset()
            return None
        if not self.segments:
            if ch in HARD:
                self.reset()
            elif self.history:
                self.history[-1].sep += ch
            return None
        keys = "".join(k for k, _ in self.segments)
        latin = "".join(l for _, l in self.segments)
        word = Word(keys, latin, self._screen(), self.word_mode, ch)
        edit = None
        if mode == word.mode:
            edit = self._convert(word)
        self._clear_word()
        if edit is None:
            self.history = (self.history + [word])[-MAX_HISTORY:]
        if ch in HARD:
            self.history = []
            self.undo = None
        return edit

    def force(self, mode):
        """Manual hotkey: flip the word being typed, or the last finished one."""
        self.undo = None
        if self.segments and not self.tainted:
            keys = "".join(k for k, _ in self.segments)
            latin = "".join(l for _, l in self.segments)
            word = Word(keys, latin, self._screen(), self.word_mode)
            self._clear_word()
        elif self.history:
            word = self.history.pop()
        else:
            return None
        target = "en" if word.mode == "ko" else "ko"
        new = word.latin if target == "en" else compose(word.keys)
        flipped = Word(word.keys, word.latin, new, target, word.sep)
        self.history = [flipped]
        return Edit(len(word.screen) + len(word.sep), new + word.sep, target)

    # ---- conversion ------------------------------------------------------
    def _convert(self, word):
        if korean_norm(word.keys) in self.exceptions:
            return None
        prev = self.history[-1].mode if self.history else None
        if decide(self.model, word.keys, word.latin, word.mode, prev) is None:
            return None
        target = "en" if word.mode == "ko" else "ko"
        words = [word]
        older_words = []
        for older in reversed(self.history):     # same source, same spaced run
            if older.mode != word.mode or " " not in older.sep:
                break
            older_words.insert(0, older)
        start = 0    # first index from which every word is eligible
        for at_start in (True, False):
            chain = []
            for older in reversed(older_words):
                if (korean_norm(older.keys) in self.exceptions
                        or not retro(self.model, older.keys, older.latin, older.mode, at_start)):
                    break
                chain.insert(0, older)
            # The lenient rule only holds if it reaches the start of the run.
            if not at_start or len(chain) == len(older_words):
                words = chain + [word]
                break
        del self.history[len(self.history) - (len(words) - 1):]
        converted = [Word(w.keys, w.latin, w.latin if target == "en" else compose(w.keys),
                          target, w.sep) for w in words]
        old = "".join(w.screen + w.sep for w in words)
        new = "".join(w.screen + w.sep for w in converted)
        # The separator being typed right now is not on screen yet.
        delete = len(old) - len(word.sep)
        self.history = (self.history + converted)[-MAX_HISTORY:]
        if word.sep not in HARD:
            self.undo = (words, converted)
        return Edit(delete, new, target)

    def _apply_undo(self):
        words, converted = self.undo
        self.undo = None
        for w in words:
            self.exceptions.add(korean_norm(w.keys))
        old = "".join(w.screen + w.sep for w in converted)
        new = "".join(w.screen + w.sep for w in words)
        del self.history[-len(converted):]
        self.history += words
        return Edit(len(old), new, words[-1].mode)
