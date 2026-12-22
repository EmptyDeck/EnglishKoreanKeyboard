"""Reference scorer: how likely is it that a run of keys was meant as Korean?

Ports must compute exactly the same features in the same order.
"""
import math
from hangul import compose, syllables

ALPHABET = "abcdefghijklmnopqrstuvwxyzQWERTOP"  # keys that change the Korean result
IDX = {c: i + 1 for i, c in enumerate(ALPHABET)}  # 0 = word boundary
V = len(ALPHABET) + 1
FEATURES = 16
LONE_OK = ("ㅋ", "ㅎ", "ㅠ", "ㅜ", "ㅇ", "ㄱ", "ㄴ", "ㄷ", "ㅅ", "ㅂ", "ㅈ")


def korean_norm(keys):
    """Shift only matters for QWERTOP; fold the rest."""
    return "".join(c if c in "QWERTOP" else c.lower() for c in keys)


def english_norm(keys):
    return keys.lower()


def trigram_indices(seq):
    a = b = 0
    for ch in seq:
        c = IDX[ch]
        yield a * V * V + b * V + c
        a, b = b, c
    yield a * V * V + b * V + 0


def trigram_logp(table, seq):
    return sum(table[i] for i in trigram_indices(seq))


def is_chat_jamo(text):
    """ㅋㅋ, ㅎㅎ, ㅠㅠ, ㅇㅇ, ㄱㄱ, ㅇㅋ ... : deliberate lone jamo."""
    if len(text) < 2 or any(ch not in LONE_OK for ch in text):
        return False
    return len(set(text)) == 1 or text in ("ㅇㅋ", "ㄴㄴ", "ㅇㅈ", "ㄱㅅ", "ㅈㅅ", "ㅊㅋ")


class Model:
    def __init__(self, ko_words, en_words, ko_tri, en_tri, weights, particles):
        self.ko_words = ko_words  # hangul eojeol -> log10(count)
        self.en_words = en_words  # lowercase word -> log10(count)
        self.ko_tri = ko_tri
        self.en_tri = en_tri
        self.weights = weights    # [bias] + FEATURES
        self.particles = particles

    def stem_score(self, text):
        """Eojeol not listed: known word + known particle/ending."""
        for cut in range(len(text) - 1, 0, -1):
            stem, tail = text[:cut], text[cut:]
            if tail in self.particles and stem in self.ko_words:
                return self.ko_words[stem]
        return 0.0

    def features(self, keys):
        keys = keys.replace("'", "")
        kk = korean_norm(keys)
        ek = english_norm(keys)
        syl = syllables(kk)
        text = "".join(s for s, _ in syl)
        n = len(keys)
        lk = trigram_logp(self.ko_tri, kk)
        le = trigram_logp(self.en_tri, ek)
        llr = (lk - le) / (n + 1)
        lone = sum(1 for s, _ in syl if not ("가" <= s <= "힣"))
        chat = is_chat_jamo(text)
        kw = self.ko_words.get(text, 0.0)
        ew = self.en_words.get(ek, 0.0)
        stem = 0.0 if kw else self.stem_score(text)
        inner_upper = any(c.isupper() for c in keys[1:])
        odd_shift = any(c.isupper() and c not in "QWERTOP" for c in keys)
        return [
            max(-8.0, min(8.0, llr)),
            max(-30.0, min(30.0, lk - le)) / 10.0,
            kw / 5.0,
            1.0 if kw else 0.0,
            ew / 7.0,
            1.0 if ew else 0.0,
            stem / 5.0,
            1.0 if stem else 0.0,
            0.0 if chat else lone / len(syl),
            1.0 if (lone and not chat) else 0.0,
            1.0 if chat else 0.0,
            min(n, 12) / 12.0,
            1.0 if n <= 2 else 0.0,
            1.0 if inner_upper else 0.0,
            1.0 if odd_shift else 0.0,
            (ew - kw) / 7.0,
        ]

    def logit(self, keys):
        w = self.weights
        return w[0] + sum(a * b for a, b in zip(w[1:], self.features(keys)))

    def p_korean(self, keys):
        z = max(-40.0, min(40.0, self.logit(keys)))
        return 1.0 / (1.0 + math.exp(-z))
