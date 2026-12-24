"""When to actually convert a finished word. A wrong conversion is far worse than a miss."""
from hangul import compose
from scorer import korean_norm, english_norm, is_chat_jamo

# logit thresholds (positive = Korean)
TO_KO = 3.0
TO_EN = -3.0
CONTEXT = 1.0
CONTRACTIONS = ("s", "m", "ll", "ve", "d", "t", "re")
# log10(count) above which the current reading is a real word we never touch
EN_KEEP = 3.7
KO_KEEP = 2.2


def decide(model, keys, latin, mode, prev=None):
    """keys: Shift-based letters of one word. latin: what an English layout prints.
    mode: current input source. prev: language of the previous word, or None.
    Returns True when the word was meant for the other language."""
    if "'" in keys:                                     # I'm, don't, it's
        base, _, tail = keys.lower().partition("'")
        if mode != "ko" or tail not in CONTRACTIONS or not (base == "i" or base in model.en_words):
            return None
        return True if any(not ("\uac00" <= ch <= "\ud7a3") and ch != "'" for ch in compose(korean_norm(keys))) else None
    # ㅇㅇ ㄴㄴ ㄱㄱ ㅋㅋ with the English source on, unless an English sentence is under way.
    if mode == "en" and latin in ("dd", "ss", "rr", "zz") and prev != "en":
        return True
    if len(keys) < 2 or len(keys) > 40:
        return None
    ek = english_norm(keys)
    ko_text = compose(korean_norm(keys))
    ew = model.en_words.get(ek, 0.0)
    kw = model.ko_words.get(ko_text, 0.0)
    broken = any(not ("\uac00" <= ch <= "\ud7a3") for ch in ko_text)
    z = model.logit(latin if mode == "en" else keys)
    if prev == "ko":
        z += CONTEXT
    elif prev == "en":
        z -= CONTEXT

    if mode == "en":
        # ㅋㅋㅋㅋ, ㅠㅠㅠ typed with the English source on ("gg", "zz" stay).
        if latin.islower() and len(set(keys)) == 1 and (len(keys) >= 4 and ko_text[0] in "ㅋㅎㅠㅜ" or len(keys) >= 3 and ko_text[0] == "ㅠ"):
            return True
        if len(latin) > 1 and latin.isupper():          # acronym
            return None
        if any(c.isupper() for c in latin[1:]) and any(c.isupper() and c not in "QWERTOP" for c in latin[1:]):
            return None                                  # camelCase
        if ew >= EN_KEEP and not (kw - ew > 0.5):
            return None
        if z < TO_KO:
            return None
        if broken and not is_chat_jamo(ko_text):
            return None
        if len(keys) == 2 and not (kw >= 3.0 or is_chat_jamo(ko_text)):
            return None
        return True
    if kw >= KO_KEEP or is_chat_jamo(ko_text):
        return None
    if z > TO_EN and not (broken and ew >= 3.0):
        return None
    if ew == 0.0 and not (broken and z <= TO_EN - 2.0 and len(keys) >= 4):
        return None
    if len(keys) == 2 and ew < 4.5:
        return None
    return True


def retro(model, keys, latin, mode, at_start):
    """An earlier short word, once a following word proved the input source was wrong.
    at_start: everything before it in this run is being converted too."""
    if len(keys) > 5 or "'" in keys:
        return False
    ek = english_norm(keys)
    ko_text = compose(korean_norm(keys))
    ew = model.en_words.get(ek, 0.0)
    kw = model.ko_words.get(ko_text, 0.0)
    if mode == "en":
        if len(latin) > 1 and latin.isupper():
            return False
        if latin == "wha":                              # 좀
            return True
        if len(keys) <= 3 and kw >= 3.0 and ew < EN_KEEP and kw - ew >= 0.7:
            return True
        if ew < 2.5 and kw >= 4.0:
            return True
        return at_start and len(keys) <= 3 and kw >= 4.5   # "so" / "to" opening a Korean sentence
    if len(keys) == 1:
        return ek in ("a", "i", "u")
    if ek in ("cd", "ls"):                              # shell commands, not ㅊㅇ / ㅣㄴ
        return True
    if len(keys) > 3 or ew < 4.5:
        return False
    if kw < KO_KEEP + 1.0 and ew - kw >= 1.5:
        return True
    return at_start and ew >= 5.5
