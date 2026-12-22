"""Build model/ from public frequency lists.

usage: python -I tools/build_model.py <corpus_dir>
corpus_dir holds ko_full.txt and en_full.txt (hermitdave/FrequencyWords, CC BY-SA 4.0).
"""
import json
import math
import os
import re
import sys

import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "tools"))
from hangul import to_keys  # noqa: E402
from scorer import V, FEATURES, Model, korean_norm, trigram_indices  # noqa: E402

KO_LIMIT, EN_LIMIT = 200_000, 60_000
HANGUL = re.compile(r"^[가-힣]+$")
LATIN = re.compile(r"^[a-z]+$")

# Words people type a lot on computers that film subtitles rarely contain.
TECH = """git npm pip sudo ssh grep sed awk curl wget yaml json html css http https api sdk url uri cli gui
async await const let var def elif else int str bool dict tuple enum struct impl func println printf stdout stderr
repo commit push pull merge rebase branch checkout clone docker kubernetes python java swift rust golang kotlin
typescript javascript react vue node nginx linux ubuntu macos windows xcode vscode github gitlab huggingface
dataset tensor torch numpy pandas llm gpt claude gemini prompt token tokens embedding finetune inference
gpu cpu ram ssd wifi bluetooth usb hdmi pdf png jpg gif mp4 csv txt exe dmg zip config env localhost
login logout signup email gmail google youtube instagram iphone ipad macbook airpods slack discord zoom notion""".split()

# Chat spelling that film subtitles do not have.
KO_SLANG = """걍 넹 넵 넴 넵넵 옙 옹 웅 엉 좀 젤 넘 낼 담 맘 땜 걔 쟤 얘 쌤 겜 셤 갠 갠톡 톡 카톡 단톡 디엠 왤케 왜케 일케 절케 글케
어케 어캐 우케 암튼 아님 아녀 아뇨 맞음 없음 있음 됨 안됨 함 했음 봤음 갔음 옴 감 중임 거임 뭐임 왜임 인듯 듯 각 실화 레알 리얼
존나 졸라 개웃겨 개좋아 개웃기네 대박 헐 헉 쌉 쌉가능 가능 불가 노잼 꿀잼 핵 극혐 인정 동의 ㄹㅇ 슴다 겠슴다 임다 함다 했슴다
해줘 해주라 해봐 돌려봐 알려줘 보내줘 냅둬 냅두자 ㅇㅋ 오키 오케 굿 굳 쩐다 쩔어 빡쳐 빡세 귀찮 귀찮아 개꿀 꿀팁 현타 멘붕
커밋 푸시 풀리퀘 머지 빌드 배포 디버깅 버그 에러 로그 서버 클라 깃허브 깃헙 코드 리팩토링 테스트 프롬프트 토큰 에이전트 클로드""".split()
EN_SLANG = """lol lmao rofl omg wtf idk idc tbh imo imho btw brb bbl afk gtg ttyl thx thanks pls plz ty np yw rn atm asap tmr tmrw
tonite nah yeah yep yup nope gonna wanna gotta kinda sorta dunno lemme gimme ya yall ur im ive dont cant wont didnt isnt whats thats
bro bruh dude sup hmm ok okay kk gg wp ez irl dm pr repo config bug fix merge deploy app apps dev prod""".split()

# Particles and endings for eojeols that are not listed as a whole.
PARTICLES = """은 는 이 가 을 를 의 에 에서 에게 께 께서 한테 한테서 로 으로 로서 으로서 로써 으로써 와 과 랑 이랑 하고
도 만 까지 부터 마저 조차 밖에 처럼 같이 보다 마다 쯤 씩 뿐 대로 만큼 요 이요 야 이야 아 여 이여 나 이나 든 이든
라도 이라도 인 일 임 입니다 입니까 이다 이에요 예요 였다 이었다 였어 이었어 였어요 이었어요 인데 인가 인가요 이네 이네요 이죠 죠
에는 에도 에서는 에서도 으로는 로는 에게는 한테는 까지는 부터는 만은 만이 들 들은 들이 들을 들의 들도 들에게
하다 한다 해 해요 했어 했어요 했다 합니다 합니까 하는 한 할 함 하기 하고 하면 해서 했는데 하는데 하게 하지 했음 해야
되다 된다 돼 돼요 됐어 됐어요 됐다 됩니다 되는 된 될 됨 되기 되고 되면 돼서 됐는데 되는데 되게 되지 돼야""".split()


def read_freq(path, pattern, limit):
    words = {}
    with open(path, encoding="utf-8") as f:
        for line in f:
            parts = line.split()
            if len(parts) != 2 or not pattern.match(parts[0]):
                continue
            words[parts[0]] = int(parts[1])
            if len(words) >= limit:
                break
    return words


def trigram_table(weighted_keys):
    counts = np.zeros(V ** 3, dtype=np.float64)
    for keys, weight in weighted_keys:
        for i in trigram_indices(keys):
            counts[i] += weight
    c = counts.reshape(V * V, V)
    # Interpolate with the bigram (context = previous key) for unseen contexts.
    bi = c.reshape(V, V, V).sum(axis=0) + 0.1
    bi /= bi.sum(axis=1, keepdims=True)
    prior = np.tile(bi, (V, 1))
    alpha = 5.0
    p = (c + alpha * prior) / (c.sum(axis=1, keepdims=True) + alpha)
    return [round(float(x), 3) for x in np.log(p).reshape(-1)]


def train(model, ko, en, rng):
    """Logistic regression; a fifth of each lexicon is hidden to learn unseen words."""
    X, y, w = [], [], []
    for label, items, lex in ((1, ko, model.ko_words), (0, en, model.en_words)):
        words = [k for k, _ in items]
        p = np.array([c for _, c in items], dtype=np.float64) ** 0.4
        p /= p.sum()
        for i in rng.choice(len(words), size=60_000, p=p):
            keys = words[i]
            entry = items[i][0]
            lexkey = model_key(entry, label)
            hidden = None
            if rng.random() < 0.2 and lexkey in lex:
                hidden = lex.pop(lexkey)
            typed = keys
            r = rng.random()
            if label == 0 and r < 0.10:
                typed = keys[0].upper() + keys[1:]
            elif label == 0 and r < 0.12:
                typed = keys.upper()
            X.append(model.features(typed))
            y.append(label)
            w.append(1.0)
            if hidden is not None:
                lex[lexkey] = hidden
    X = np.hstack([np.ones((len(X), 1)), np.array(X)])
    y = np.array(y, dtype=np.float64)
    beta = np.zeros(FEATURES + 1)
    lam = 1e-2
    for _ in range(40):  # Newton iterations
        p = 1 / (1 + np.exp(-np.clip(X @ beta, -30, 30)))
        g = X.T @ (p - y) + lam * beta
        h = (X * (p * (1 - p))[:, None]).T @ X + lam * np.eye(len(beta))
        step = np.linalg.solve(h, g)
        beta -= step
        if np.abs(step).max() < 1e-6:
            break
    return [round(float(b), 5) for b in beta]


def model_key(keys, label):
    from hangul import compose
    return compose(keys) if label else keys


def main(corpus):
    rng = np.random.default_rng(7)
    ko_counts = read_freq(os.path.join(corpus, "ko_full.txt"), HANGUL, KO_LIMIT)
    en_counts = read_freq(os.path.join(corpus, "en_full.txt"), LATIN, EN_LIMIT)
    top = max(en_counts.values())
    for t in TECH:
        t = t.lower()
        if t.isalpha():
            en_counts[t] = max(en_counts.get(t, 0), top // 20_000)

    ko_top = max(ko_counts.values())
    for word in KO_SLANG:
        if HANGUL.match(word):
            ko_counts[word] = max(ko_counts.get(word, 0), ko_top // 30)
    for word in EN_SLANG:
        en_counts[word] = max(en_counts.get(word, 0), top // 5_000)

    ko_items = [(korean_norm(to_keys(word)), c) for word, c in ko_counts.items()]
    en_items = [(word, c) for word, c in en_counts.items()]
    ko_tri = trigram_table((k, math.sqrt(c)) for k, c in ko_items)
    en_tri = trigram_table((k, math.sqrt(c)) for k, c in en_items)

    ko_words = {w: round(math.log10(c + 1), 3) for w, c in ko_counts.items() if c >= 2}
    en_words = {w: round(math.log10(c + 1), 3) for w, c in en_counts.items() if len(w) > 1 or w in ("a", "i")}
    particles = set(PARTICLES)

    model = Model(ko_words, en_words, ko_tri, en_tri, [0.0] * (FEATURES + 1), particles)
    weights = train(model, ko_items, en_items, rng)

    out = os.path.join(ROOT, "model")
    os.makedirs(out, exist_ok=True)
    for name, lex in (("ko_words.tsv", ko_words), ("en_words.tsv", en_words)):
        with open(os.path.join(out, name), "w", encoding="utf-8", newline="\n") as f:
            for word, score in lex.items():
                f.write(f"{word}\t{score}\n")
    with open(os.path.join(out, "model.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump({"version": 1, "weights": weights, "particles": sorted(particles),
                   "ko_tri": ko_tri, "en_tri": en_tri}, f, ensure_ascii=False, separators=(",", ":"))
    print("ko", len(ko_words), "en", len(en_words))
    print("weights", weights)


if __name__ == "__main__":
    main(sys.argv[1])
