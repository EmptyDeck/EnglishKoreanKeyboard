"""Measure wrong conversions and misses on sentences never used for training.

usage: python -I tools/evaluate.py <corpus_dir>   (Tatoeba kor/eng sentence exports, CC BY 2.0 FR)
"""
import bz2
import json
import os
import random
import sys
from collections import Counter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "tools"))
from hangul import compose, to_keys  # noqa: E402
from engine import Engine, SOFT, HARD  # noqa: E402
from scorer import Model, korean_norm  # noqa: E402


def load_model():
    def lex(name):
        with open(os.path.join(ROOT, "model", name), encoding="utf-8") as f:
            return {w: float(s) for w, s in (line.rstrip("\n").split("\t") for line in f)}
    with open(os.path.join(ROOT, "model", "model.json"), encoding="utf-8") as f:
        m = json.load(f)
    return Model(lex("ko_words.tsv"), lex("en_words.tsv"), m["ko_tri"], m["en_tri"],
                 m["weights"], set(m["particles"]))


def sentences(corpus, name, limit):
    with bz2.open(os.path.join(corpus, name), "rt", encoding="utf-8") as f:
        rows = [line.rstrip("\n").split("\t")[2] for line in f]
    random.Random(1).shuffle(rows)
    return rows[:limit]


def clean(row, lang):
    """The sentence as this keyboard can type it, or None."""
    row = row.replace("\u2019", "'").replace("\u201c", '"').replace("\u201d", '"').replace("\u2026", "...")
    ok = SOFT + "0123456789"
    for c in row:
        if c in ok or (c.isascii() and c.isalpha()) or (lang == "ko" and ("\uac00" <= c <= "\ud7a3" or "\u3131" <= c <= "\u3163")):
            continue
        return None
    if lang == "ko" and any(c.isascii() and c.isalpha() for c in row):
        return None
    return row + "\n"


def type_sentence(model, text, lang, mode):
    """Simulate typing `text` (intended language `lang`) starting with input source `mode`.
    Returns (final screen, number of edits)."""
    engine = Engine(model)
    committed, live = "", ""   # live = current IME word, recomputed from keys
    live_keys = ""
    edits = 0
    for ch in text:
        letters = to_keys(ch) if (lang == "ko" and ch not in SOFT + HARD and not ch.isdigit()) else (ch if ch.isalpha() else None)
        if letters:
            for k in letters:
                engine.letter(k, k, mode)
                live_keys += k
                live = compose(live_keys) if mode == "ko" else live_keys
        else:
            screen = committed + live
            edit = engine.boundary(ch, mode)
            if edit:
                edits += 1
                screen = screen[:len(screen) - edit.delete] + edit.text
                mode = edit.mode
            else:
                screen += ch
            committed, live, live_keys = screen, "", ""
    return committed + live, edits


def run(model, rows, lang, mode):
    total = exact = 0
    bad = Counter()
    for row in rows:
        text = clean(row, lang)
        if text is None:
            continue
        total += 1
        screen, edits = type_sentence(model, text, lang, mode)
        if screen == text:
            exact += 1
        else:
            for want, got in zip(text.split(), screen.split()):
                if want != got:
                    bad[f"{want}>{got}"] += 1
    return total, exact, bad


def main(corpus):
    model = load_model()
    ko = sentences(corpus, "kor_sentences.tsv.bz2", 8000)
    en = sentences(corpus, "eng_sentences.tsv.bz2", 8000)
    for title, rows, lang, mode in (
            ("Korean sentence, EN mode left on", ko, "ko", "en"),
            ("English sentence, KO mode left on", en, "en", "ko"),
            ("English sentence, correct mode", en, "en", "en"),
            ("Korean sentence, correct mode", ko, "ko", "ko")):
        total, exact, bad = run(model, rows, lang, mode)
        print(f"{title}: {total} sentences, fully correct {exact} ({100 * exact / total:.2f}%)")
        print("   worst:", [f"{w} x{c}" for w, c in bad.most_common(25)])


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    main(sys.argv[1])
