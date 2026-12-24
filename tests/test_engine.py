"""Behaviour tests. usage: python tests/test_engine.py"""
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "tools"))
from engine import Engine, HARD, SOFT  # noqa: E402
from evaluate import load_model  # noqa: E402
from hangul import compose  # noqa: E402


class Screen:
    """A text field plus an IME: applies keystrokes and the engine's edits."""

    def __init__(self, engine, mode="en"):
        self.e, self.mode, self.done, self.live = engine, mode, "", ""

    def text(self):
        return self.done + (compose(self.live) if self.mode == "ko" else self.live)

    def apply(self, edit, otherwise):
        now = self.text()
        if edit:
            now = now[:len(now) - edit.delete] + edit.text
            self.mode = edit.mode
            self.done, self.live = now, ""
        else:
            otherwise(now)
        return self

    def type(self, keys):
        for k in keys:
            if k == "\b":
                edit = self.e.backspace()

                def erase(now):
                    if self.live:          # good enough for one-key-per-jamo tests
                        self.live = self.live[:-1]
                    else:
                        self.done = self.done[:-1]
                self.apply(edit, erase)
            elif k.isalpha():
                self.e.letter(k, k, self.mode)
                self.live += k
            else:
                edit = self.e.boundary(k, self.mode)

                def put(now, k=k):
                    self.done, self.live = now + k, ""
                self.apply(edit, put)
        return self


MODEL = load_model()
FAILS = []


def check(name, keys, expected, mode="en", end_mode=None):
    s = Screen(Engine(MODEL), mode).type(keys)
    ok = s.text() == expected and (end_mode is None or s.mode == end_mode)
    if not ok:
        FAILS.append(f"{name}: typed {keys!r} [{mode}] -> {s.text()!r} [{s.mode}], want {expected!r}")


check("basic ko", "dkssudgktpdy ", "안녕하세요 ", end_mode="ko")
check("basic en", "hello ", "hello ", mode="ko", end_mode="en")
check("english stays", "hello world this is fine. ", "hello world this is fine. ")
check("korean stays", "dkssud qksrkqtmqslek ", "안녕 반갑습니다 ", mode="ko", end_mode="ko")
check("code", "git commit -m fix && ls ", "git commit -m fix && ls ")
check("url", "https://github.com/EmptyDeck ", "https://github.com/EmptyDeck ")
check("email", "someone@example.com ", "someone@example.com ")
check("acronym", "NASA CPU GPU ", "NASA CPU GPU ")
check("camel", "getElementById ", "getElementById ")
check("digits token", "rk3588 ", "rk3588 ")
check("retro ko", "sks dhsmf wlqdp rksek ", "난 오늘 집에 간다 ")
check("retro en", "I want to go home ", "I want to go home ", mode="ko")
check("contraction", "I'm not sure ", "I'm not sure ", mode="ko")
check("enter", "dkssudgktpdy\n", "안녕하세요\n")
check("undo", "dkssud \b", "dkssud ", end_mode="en")
check("undo remembers", "dkssud \bdkssud ", "dkssud dkssud ")
check("backspace then retype", "dkssux\bdgktpdy ", "안녕하세요 ")
check("chat", "zzzz ", "ㅋㅋㅋㅋ ")
check("chat zz", "zz ", "ㅋㅋ ")
check("retro wha", "wha qhsownj ", "좀 보내줘 ")
check("retro cd", "cd Documents ", "cd Documents ", mode="ko")
check("retro ls", "ls -la ", "ls -la ", mode="ko")
check("punct", "dkssudgktpdy. qksrkqtmqslek! ", "안녕하세요. 반갑습니다! ")

# manual switch
e = Engine(MODEL)
s = Screen(e).type("rm ")
edit = e.force("en")
if not edit or (edit.delete, edit.text, edit.mode) != (3, "그 ", "ko"):
    FAILS.append(f"force last word: {edit}")
s = Screen(Engine(MODEL)).type("rm")
edit = s.e.force("en")
if not edit or (edit.delete, edit.text, edit.mode) != (2, "그", "ko"):
    FAILS.append(f"force current word: {edit}")

print("\n".join(FAILS) or "ALL OK")
sys.exit(1 if FAILS else 0)
