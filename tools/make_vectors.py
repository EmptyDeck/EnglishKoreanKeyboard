"""Write model/vectors.jsonl: the behaviour every port must reproduce exactly.

usage: python tools/make_vectors.py
"""
import json
import os
import random
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "tools"))
from engine import Engine  # noqa: E402
from evaluate import load_model  # noqa: E402
from hangul import compose, to_keys, syllables  # noqa: E402


def main():
    rng = random.Random(11)
    model = load_model()
    ko = sorted(model.ko_words)
    en = sorted(model.en_words)
    ko_top = sorted(model.ko_words, key=model.ko_words.get, reverse=True)[:3000]
    en_top = sorted(model.en_words, key=model.en_words.get, reverse=True)[:3000]
    fixed = ["dkssudgktpdy", "gksrmf", "rkqtdl", "dlfrek", "ghkrwls", "the", "rt", "hk", "dhkdnjf", "Rhkwpd",
             "zzzz", "bbb", "I'm", "don't", "NASA", "getElementById", "a", "i", "rm", "sks", "qkqh"]
    lines = []
    words = list(fixed)
    for _ in range(600):
        words.append(to_keys(rng.choice(ko_top)))
        words.append(rng.choice(en_top))
        words.append(to_keys(rng.choice(ko)))
        words.append(rng.choice(en))
        words.append("".join(rng.choice("qwertyuiopasdfghjklzxcvbnmQWERTOP") for _ in range(rng.randint(1, 9))))
    for k in words:
        lines.append({"t": "compose", "keys": k, "text": compose(k), "counts": [n for _, n in syllables(k)]})
        lines.append({"t": "logit", "keys": k, "z": round(model.logit(k), 6)})

    for _ in range(1500):
        engine = Engine(model)
        mode = rng.choice(["en", "ko"])
        events, edits = [], []

        def emit(event, edit):
            nonlocal mode
            events.append(event)
            edits.append(None if edit is None else [edit.delete, edit.text, edit.mode])
            if edit:
                mode = edit.mode

        for _ in range(rng.randint(1, 8)):
            r = rng.random()
            if r < 0.40:
                keys = to_keys(rng.choice(ko_top))
            elif r < 0.75:
                keys = rng.choice(en_top)
            elif r < 0.85:
                keys = rng.choice(["sks", "so", "to", "rm", "I", "a", "do", "go", "spj", "I'm", "it's", "zzzz"])
            elif r < 0.93:
                keys = rng.choice(en_top).capitalize()
            else:
                keys = "".join(rng.choice("asdfghjklqwe") for _ in range(rng.randint(1, 6)))
            for ch in keys:
                if ch.isalpha():
                    caps = rng.random() < 0.01
                    latin = ch.swapcase() if caps else ch
                    emit(["l", ch, latin, mode], engine.letter(ch, latin, mode))
                else:
                    emit(["b", ch, mode], engine.boundary(ch, mode))
                if rng.random() < 0.04:
                    for _ in range(rng.randint(1, 3)):
                        emit(["bs"], engine.backspace())
            r = rng.random()
            sep = " " if r < 0.75 else rng.choice([". ", ", ", "? ", "\n", "\t", "1", "@", "/", ") ", "  "])
            for ch in sep:
                emit(["b", ch, mode], engine.boundary(ch, mode))
            r = rng.random()
            if r < 0.07:
                emit(["bs"], engine.backspace())
            elif r < 0.10:
                emit(["force", mode], engine.force(mode))
            elif r < 0.12:
                emit(["reset"], engine.reset())
            elif r < 0.15:
                mode = "ko" if mode == "en" else "en"
        lines.append({"t": "session", "events": events, "edits": edits})

    with open(os.path.join(ROOT, "model", "vectors.jsonl"), "w", encoding="utf-8", newline="\n") as f:
        for line in lines:
            f.write(json.dumps(line, ensure_ascii=False, separators=(",", ":")) + "\n")
    n = sum(1 for l in lines if l["t"] == "session" for e in l["edits"] if e)
    print(len(lines), "vectors,", n, "edits inside sessions")


if __name__ == "__main__":
    main()
