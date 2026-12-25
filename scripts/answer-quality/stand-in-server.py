# A stand-in for the Thambi server, for scripts/test-answer-quality.sh: it answers on this Mac only,
# with ready-made sentences, and never asks an AI. What it was sent is written to a folder, so the
# test can look at it.
#
#   python3 -I stand-in-server.py <folder> <questions it answers before today's pictures are used up>

import http.server
import json
import os
import sys

folder, allowed = sys.argv[1], int(sys.argv[2])
TOKEN = "thb_" + "stand-in-token-for-the-test-only-000000000"
count = 0

# Two right ones (one spoken, one pointing inside), one wrong, one pointing beside its place.
ANSWERS = {
    "what is this slide about": "this slide shows the three way handshake, which is how TCP opens a connection. [POINT:300,45:title]",
    "what does the server send back": "the server sends a SYN-ACK with sequence number three hundred. [POINT:575,340:syn ack]",
    "which message comes last": "the last message is SYN-ACK. [POINT:20,440:last message]",
}


class Handler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def reply(self, code, kind, body, headers=()):
        self.send_response(code)
        self.send_header("content-type", kind)
        self.send_header("content-length", str(len(body)))
        for name, value in headers:
            self.send_header(name, value)
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):
        global count
        body = json.loads(self.rfile.read(int(self.headers["content-length"])))
        if self.path != "/v1/messages" or self.headers["authorization"] != "Bearer " + TOKEN:
            return self.reply(401, "application/json", b'{"error":{"message":"Not for you."}}')
        if count >= allowed:
            refusal = {"type": "error", "error": {"type": "upload_allowance_error", "message": "Today's pictures are used up. They come back at midnight IST."}}
            return self.reply(429, "application/json", json.dumps(refusal).encode())
        count += 1
        with open(os.path.join(folder, f"{count}.json"), "w") as file:
            json.dump(body, file)
        asked = body["messages"][-1]["content"][-1]["text"]
        words = ANSWERS.get(asked, "i can't tell from here.")
        events = [{"type": "message_start", "message": {"usage": {"input_tokens": 1130, "cache_read_input_tokens": 0 if count == 1 else 4100, "cache_creation_input_tokens": 4100 if count == 1 else 0}}}]
        events += [{"type": "content_block_delta", "delta": {"type": "text_delta", "text": part}} for part in (words[:20], words[20:])]
        events += [{"type": "message_delta", "delta": {"stop_reason": "end_turn"}, "usage": {"output_tokens": 45}}, {"type": "message_stop"}]
        stream = "".join(f"event: {e['type']}\ndata: {json.dumps(e)}\n\n" for e in events).encode()
        self.reply(200, "text/event-stream", stream, [("x-thambi-questions-left", str(50 - count)), ("x-thambi-uploads-left", str(allowed - count))])


server = http.server.HTTPServer(("127.0.0.1", 0), Handler)
with open(os.path.join(folder, "port"), "w") as file:
    file.write(str(server.server_port))
server.serve_forever()
