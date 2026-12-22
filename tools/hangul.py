"""2-beolsik (dubeolsik) composition on QWERTY keystrokes.

A "key" is an ASCII letter; uppercase means Shift was held.
This is the reference implementation: the Swift and C# ports must match it
(see model/vectors.jsonl).
"""

CHO = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ"
JUNG = "ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ"
JONG = ["", "ㄱ", "ㄲ", "ㄳ", "ㄴ", "ㄵ", "ㄶ", "ㄷ", "ㄹ", "ㄺ", "ㄻ", "ㄼ", "ㄽ", "ㄾ", "ㄿ", "ㅀ", "ㅁ",
        "ㅂ", "ㅄ", "ㅅ", "ㅆ", "ㅇ", "ㅈ", "ㅊ", "ㅋ", "ㅌ", "ㅍ", "ㅎ"]

KEY_TO_JAMO = dict(zip("qwertyuiopasdfghjklzxcvbnm", "ㅂㅈㄷㄱㅅㅛㅕㅑㅐㅔㅁㄴㅇㄹㅎㅗㅓㅏㅣㅋㅌㅊㅍㅠㅜㅡ"))
KEY_TO_JAMO.update(zip("QWERTOP", "ㅃㅉㄸㄲㅆㅒㅖ"))
for _k in "YUIASDFGHJKLZXCVBNM":
    KEY_TO_JAMO[_k] = KEY_TO_JAMO[_k.lower()]

VOWEL_PAIRS = {("ㅗ", "ㅏ"): "ㅘ", ("ㅗ", "ㅐ"): "ㅙ", ("ㅗ", "ㅣ"): "ㅚ", ("ㅜ", "ㅓ"): "ㅝ",
               ("ㅜ", "ㅔ"): "ㅞ", ("ㅜ", "ㅣ"): "ㅟ", ("ㅡ", "ㅣ"): "ㅢ"}
JONG_PAIRS = {("ㄱ", "ㅅ"): "ㄳ", ("ㄴ", "ㅈ"): "ㄵ", ("ㄴ", "ㅎ"): "ㄶ", ("ㄹ", "ㄱ"): "ㄺ",
              ("ㄹ", "ㅁ"): "ㄻ", ("ㄹ", "ㅂ"): "ㄼ", ("ㄹ", "ㅅ"): "ㄽ", ("ㄹ", "ㅌ"): "ㄾ",
              ("ㄹ", "ㅍ"): "ㄿ", ("ㄹ", "ㅎ"): "ㅀ", ("ㅂ", "ㅅ"): "ㅄ"}
JONG_SPLIT = {v: k for k, v in JONG_PAIRS.items()}


def _render(cho, jung, jong):
    if cho and jung:
        return chr(0xAC00 + CHO.index(cho) * 588 + JUNG.index(jung) * 28 + JONG.index(jong))
    return cho or jung


def syllables(keys):
    """Return [(text, key_count), ...] as an OS IME would compose `keys`."""
    out = []
    cho = jung = jong = ""
    n = 0

    def flush():
        nonlocal cho, jung, jong, n
        if n:
            out.append((_render(cho, jung, jong), n))
        cho = jung = jong = ""
        n = 0

    for key in keys:
        j = KEY_TO_JAMO.get(key)
        if j is None:          # apostrophe etc.: commits and passes through
            flush()
            out.append((key, 1))
            continue
        if j in JUNG:
            if jong:
                # The (last) final consonant moves to the new syllable.
                if jong in JONG_SPLIT:
                    keep, move = JONG_SPLIT[jong]
                else:
                    keep, move = "", jong
                jong = keep
                n -= 1
                flush()
                cho, jung, n = move, j, 2
            elif jung and (jung, j) in VOWEL_PAIRS:
                jung = VOWEL_PAIRS[(jung, j)]
                n += 1
            elif cho and not jung:
                jung = j
                n += 1
            else:
                flush()
                jung, n = j, 1
        else:
            if cho and jung and not jong and j in JONG:
                jong = j
                n += 1
            elif jong and (jong, j) in JONG_PAIRS:
                jong = JONG_PAIRS[(jong, j)]
                n += 1
            else:
                flush()
                cho, n = j, 1
    flush()
    return out


def compose(keys):
    return "".join(s for s, _ in syllables(keys))


_JAMO_TO_KEYS = {}
for _key in "qwertyuiopasdfghjklzxcvbnmQWERTOP":
    _JAMO_TO_KEYS[KEY_TO_JAMO[_key]] = _key
for (_a, _b), _c in list(VOWEL_PAIRS.items()) + list(JONG_PAIRS.items()):
    _JAMO_TO_KEYS[_c] = _JAMO_TO_KEYS[_a] + _JAMO_TO_KEYS[_b]


def to_keys(text):
    """Inverse of compose for Hangul text. Returns None for anything else."""
    out = []
    for ch in text:
        code = ord(ch) - 0xAC00
        if 0 <= code < 11172:
            out.append(_JAMO_TO_KEYS[CHO[code // 588]])
            out.append(_JAMO_TO_KEYS[JUNG[code % 588 // 28]])
            if code % 28:
                out.append(_JAMO_TO_KEYS[JONG[code % 28]])
        elif ch in _JAMO_TO_KEYS:
            out.append(_JAMO_TO_KEYS[ch])
        else:
            return None
    return "".join(out)
