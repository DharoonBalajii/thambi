#!/bin/zsh
# Tests scripts/answer-quality.sh from end to end against a stand-in server on this Mac: no real
# server, no Keychain, no cost. (How answers are judged is tested in scripts/run-tests.sh.)
set -e
cd "$(dirname "$0")/.."
work=$(mktemp -d)
server=0
trap 'kill $server 2>/dev/null; rm -rf "$work"' EXIT
mkdir $work/sent
/usr/bin/python3 -I scripts/answer-quality/stand-in-server.py $work/sent 6 &
server=$!
for _ in {1..50}; do [[ -s $work/sent/port ]] && break; sleep 0.1; done

export THAMBI_ANSWERS_FLAGS="-D DEBUG" THAMBI_ANSWERS_FOLDER=$work/runs THAMBI_DEBUG_CLOUD_TOKEN=thb_stand-in-token-for-the-test-only-000000000
result=0
sent() { ls $work/sent | grep -c '\.json$' || true }
run() { said=$1; shift; print -r -- "$said" | scripts/answer-quality.sh -ThambiDebugCloudServer http://127.0.0.1:$(<$work/sent/port) "$@" > $work/out 2>&1 || true }
expect() { # what, the wanted number of requests so far, a line the tool has to have written
  if [[ $(sent) == $2 ]] && grep -qF -- "$3" $work/out; then print "ok: $1"; else print "FAIL: $1 ($(sent) sent, wanted $2, and: $3)"; cat $work/out; result=1; fi
}

run yes;                              expect "without the flag nothing is sent" 0 "Nothing was sent. To ask them"
run no --ask-for-real;                expect "without a yes nothing is sent" 0 "Nothing was sent."
run yes --ask-for-real --first 4;     expect "four questions are asked" 4 "4 of 4. why is the ack number one hundred and one: wrong"
expect "the table says what was right, where it pointed and what it cost" 4 "Right: 2 of 4. Pointed right: 1 of 2."
expect "a wrong one is shown with what is missing" 4 "Missing: client. Says: the last message is syn ack."
expect "tokens and pointing are in the table" 4 "| 2 | what does the server send back | yes | inside | 1130 | 4100 | 0 | 45 |"
run yes --right 4;                    expect "a person can overrule" 4 "Right: 3 of 4."
run yes --ask-for-real --first 4;     expect "nothing is asked twice" 4 "All of these are answered."
run yes --ask-for-real --first 10;    expect "it stops when today's pictures are used up, and keeps the rest" 6 "Today's pictures are used up."
run yes;                              expect "and goes on from there" 6 "44 to ask now, 6 of 50 answered so far"
run yes --again --ask-for-real --limit 0.1; expect "a limit below one dear answer asks nothing" 6 "the next answer could pass the limit"
run yes --first 51;                   expect "a wrong number is refused" 6 "--first takes a number from 1 to 50."

# The request is the app's: instructions kept for the next question, the picture with its label, the words last.
/usr/bin/python3 -I - $work/sent/2.json <<'PY' || result=1
import base64, json, sys
body = json.load(open(sys.argv[1]))
content = body["messages"][0]["content"]
picture = base64.b64decode(content[0]["source"]["data"])
checks = {
    "the app's instructions, kept in the cache": body["system"][0]["text"].startswith("you're thambi") and "[MARK:" in body["system"][0]["text"] and "cache_control" in body["system"][0],
    "the picture and its size": picture[:2] == b"\xff\xd8" and content[0]["source"]["media_type"] == "image/jpeg" and "1152x720" in content[1]["text"],
    "the question comes last": content[-1]["text"] == "what does the server send back",
    "the answer has a longest length": 0 < body["max_tokens"] <= 3000,
}
for name, ok in checks.items():
    print("ok:" if ok else "FAIL:", name)
sys.exit(0 if all(checks.values()) else 1)
PY
[[ $result == 0 ]] && print "ALL PASSED" || print "SOME FAILED"
exit $result
