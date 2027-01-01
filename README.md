<img src="assets/icon-mac-1024.png" width="128" align="right" alt="">

# AutoHangulEnglish — 자동 한영 변환기 (v2)

한/영 상태를 잘못 두고 쳐도, 단어가 끝나는 순간 알아서 고쳐 줍니다. macOS와 Windows.

![Use Demo Gif](assets/demo.gif)

```
dkssudgktpdy␣   →  안녕하세요␣   (영문 상태였음 → 한글로 바꾸고 입력기도 한글로)
ㅗ디ㅣㅐ␣       →  hello␣        (한글 상태였음)
sks dhsmf␣      →  난 오늘␣      (뒤 단어로 확신이 생기면 앞의 짧은 단어까지 소급)
```

## 쓰는 법

| 동작 | 방법 |
|---|---|
| 방금 바뀐 것 되돌리기 | 바로 `Backspace` (그 단어는 다시 안 바꿈) |
| 직전 단어 직접 바꾸기 | 왼쪽 + 오른쪽 `Shift` 동시에 |
| 일시정지 / 재개 | `1` `2` `3` 동시에, 또는 트레이·메뉴 막대 |
| 특정 앱에서 끄기 | 트레이·메뉴 막대 → "○○ 에서 끄기" |

## 설치

**Windows** (Microsoft 한글 2벌식)

```powershell
dotnet publish windows/App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o dist/windows
dist\windows\AutoHangulEnglish.exe
```

**macOS** 13 이상 (ABC + 두벌식)

```sh
./mac/build.sh          # mac/dist/AutoHangulEnglish.app
```

처음 실행하면 시스템 설정 → 개인정보 보호 및 보안 → 손쉬운 사용에서 허용해 주세요. 허용하면 바로 동작합니다.

## 정확도

학습에 쓰지 않은 Tatoeba 문장 각 8,000개를 키 단위로 시뮬레이션한 결과입니다 (`tools/evaluate.py`).

| 상황 | 문장 전체가 의도대로 |
|---|---|
| 영어를 제대로 친 경우 (바꾸면 안 됨) | 100.00% |
| 한글을 제대로 친 경우 (바꾸면 안 됨) | 100.00% |
| 한글 문장을 영문 상태로 | 97.76% |
| 영어 문장을 한글 상태로 | 97.85% |

문장 모음에는 코드, 신조어, 사람 이름이 적으므로 실사용 수치는 이보다 낮을 수 있습니다.

## 개인정보

- 모든 처리는 기기 안에서 합니다. 네트워크 코드가 없습니다.
- 친 글자는 메모리에만 두고, 기록하지 않습니다. 저장하는 것은 **되돌리기 한 단어**뿐입니다.
- 비밀번호 칸은 건드리지 않습니다.

## 알려진 한계

- 1~2타 단어 하나만으로는 구분할 수 없어 그대로 둡니다 (양쪽 Shift로 바꾸세요).
- Windows에서 관리자 권한 창은, 앱도 관리자 권한으로 실행해야 동작합니다.
- 자동완성이 글자를 미리 골라 두는 입력창(주소창 등)에서 `Enter`로 바꾸면 한 글자 어긋날 수 있습니다.
- 3벌식은 지원하지 않습니다.

## 구조

```
tools/    기준 구현(파이썬), 모델 생성, 평가
model/    단어 목록, 가중치, 이식 검증 데이터 7,542건
windows/  Core(C#), App, CoreTests, E2E(실제 IME 시험)
mac/      Core(Swift), App, CoreTests
```

```sh
python tests/test_engine.py
dotnet run -c Release --project windows/CoreTests -- model/vectors.jsonl
swift run -c release --package-path mac CoreTests ../model/vectors.jsonl
python tools/build_model.py <말뭉치 폴더>   # 모델을 다시 만들면 make_vectors.py도 실행
```

데이터 출처와 라이선스는 [NOTICE.md](NOTICE.md)를 보세요. 1.x 버전은 `main` 브랜치 기록에 있습니다.
