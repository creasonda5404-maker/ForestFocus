"""A stand-in for Spotify's light player (Soloist) for UI tests: a local WebSocket server that speaks the same
event / command shapes, logged in and playing. Standard library only.

usage: python -I mock_soloist.py PORT SECONDS LOGFILE
"""
import base64, hashlib, json, select, socket, struct, sys, time

PORT, SECONDS, LOG = int(sys.argv[1]), float(sys.argv[2]), sys.argv[3]


def item(uri, title, artists, album, ms, cover):
    covers = [{"url": cover, "size": "default"}] if cover else []
    return {
        "uri": uri, "entity_type": "track",
        "decorations": {
            "identity": {"name": title},
            "playback": {"duration_ms": ms, "content_ratings": []},
            "creators": [{"entity": {"uri": "spotify:artist:x%d" % i, "decorations": {"identity": {"name": a}}}} for i, a in enumerate(artists)],
            "parent": {"entity": {"uri": "spotify:album:y", "decorations": {"identity": {"name": album}, "visual_identity": {"cover": covers}}}},
        },
    }


TRACKS = [
    item("spotify:track:7tFiyTwD0nx5a1eklYtX2J", "Bohemian Rhapsody", ["Queen"], "A Night at the Opera", 354320, "https://picsum.photos/seed/forestfocus1/300/300"),
    item("spotify:track:2", "Dreams", ["Fleetwood Mac"], "Rumours", 257800, "https://picsum.photos/seed/forestfocus2/300/300"),
    item("spotify:track:3", "Midnight City", ["M83"], "Hurry Up, We're Dreaming", 243960, ""),
    item("spotify:track:4", "Sunflower", ["Post Malone", "Swae Lee"], "Hollywood's Bleeding", 158040, ""),
    item("spotify:track:5", "Intro", ["The xx"], "xx", 127920, ""),
]
state = {"i": 0, "status": "playing", "pos": 61000.0, "at": time.time(), "volume": 64, "shuffle": False, "repeat": "off", "active": True}


def now_pos():
    if state["status"] == "playing":
        return state["pos"] + (time.time() - state["at"]) * 1000.0
    return state["pos"]


def playback_state():
    return {"type": "playback_state", "status": state["status"], "item": TRACKS[state["i"]],
            "context": {"uri": "spotify:playlist:37i9dQZF1DX8NTLI2TtZa6", "decorations": {"identity": {"name": "Late Night Focus"}}},
            "position": {"position_ms": int(now_pos()), "speed": 1.0}, "volume": state["volume"], "is_active": state["active"],
            "options": {"shuffle": state["shuffle"], "repeat": state["repeat"]},
            "available_actions": {"play": True, "pause": True, "skip_next": True, "skip_prev": True, "seek": True, "set_shuffle": True, "set_repeat_context": True, "set_repeat_track": True}}


def queue():
    up = [{"uid": "u%d" % k, "source": "context", "item": TRACKS[(state["i"] + k) % len(TRACKS)]} for k in range(1, len(TRACKS))]
    return {"type": "queue_changed", "previous": [], "upcoming": up}


def auth():
    return {"type": "auth_state", "logged_in": True, "is_active": state["active"], "device_name": "Forest Focus"}


def frame(text):
    data = text.encode("utf-8")
    n = len(data)
    if n < 126:
        head = bytes([0x81, n])
    elif n < 65536:
        head = bytes([0x81, 126]) + struct.pack(">H", n)
    else:
        head = bytes([0x81, 127]) + struct.pack(">Q", n)
    return head + data


def parse(buf):
    out = []
    while len(buf) >= 2:
        op = buf[0] & 0x0F
        masked = buf[1] & 0x80
        n = buf[1] & 0x7F
        off = 2
        if n == 126:
            if len(buf) < 4: break
            n = struct.unpack(">H", buf[2:4])[0]; off = 4
        elif n == 127:
            if len(buf) < 10: break
            n = struct.unpack(">Q", buf[2:10])[0]; off = 10
        need = off + (4 if masked else 0) + n
        if len(buf) < need: break
        if masked:
            mask = buf[off:off + 4]; off += 4
            payload = bytes(b ^ mask[k % 4] for k, b in enumerate(buf[off:off + n]))
        else:
            payload = buf[off:off + n]
        out.append((op, payload))
        buf = buf[need:]
    return out, buf


def log(line):
    with open(LOG, "a", encoding="utf-8") as f:
        f.write("%.2f %s\n" % (time.time() % 1000, line))


def handle(msg, send):
    cmd = msg.get("command", "")
    log("CMD " + json.dumps(msg, sort_keys=True))
    if cmd == "get_auth_state": send(auth())
    elif cmd == "get_state": send(playback_state())
    elif cmd == "get_queue": send(queue())
    elif cmd in ("play", "pause"):
        state["pos"] = now_pos(); state["at"] = time.time()
        if cmd == "play" and msg.get("uri"):
            state["i"] = 1; state["pos"] = 0
            send({"type": "track_changed", "item": TRACKS[state["i"]]})
        state["status"] = "playing" if cmd == "play" else "paused"
        send({"type": "playback_changed", "status": state["status"]})
        send({"type": "position_sync", "position": {"position_ms": int(state["pos"]), "speed": 1.0}})
    elif cmd in ("skip_next", "skip_prev"):
        state["i"] = (state["i"] + (1 if cmd == "skip_next" else -1)) % len(TRACKS)
        state["pos"] = 0; state["at"] = time.time()
        send({"type": "track_changed", "item": TRACKS[state["i"]]})
        send(playback_state())
    elif cmd == "seek":
        state["pos"] = float(msg.get("position_ms", 0)); state["at"] = time.time()
        send({"type": "position_sync", "position": {"position_ms": int(state["pos"]), "speed": 1.0}})
    elif cmd == "set_volume":
        state["volume"] = int(msg.get("volume", state["volume"]))
        send({"type": "volume_changed", "volume": state["volume"]})
    elif cmd == "set_shuffle":
        state["shuffle"] = bool(msg.get("enabled")); send({"type": "options_changed", "options": {"shuffle": state["shuffle"], "repeat": state["repeat"]}})
    elif cmd in ("set_repeat_context", "set_repeat_track"):
        on = bool(msg.get("enabled")); which = "context" if cmd.endswith("context") else "track"
        if on: state["repeat"] = which
        elif state["repeat"] == which: state["repeat"] = "off"
        send({"type": "options_changed", "options": {"shuffle": state["shuffle"], "repeat": state["repeat"]}})
    elif cmd == "add_to_queue": send(queue())
    if cmd: send({"type": "command_result", "command": cmd, "success": True})


srv = socket.socket()
srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
srv.bind(("127.0.0.1", PORT))
srv.listen(4)
srv.settimeout(0.5)
end = time.time() + SECONDS
log("LISTEN %d" % srv.getsockname()[1])
while time.time() < end:
    try:
        c, _ = srv.accept()
    except socket.timeout:
        continue
    c.settimeout(5)
    req = b""
    try:
        while b"\r\n\r\n" not in req:
            d = c.recv(4096)
            if not d: break
            req += d
        key = [l.split(b":", 1)[1].strip() for l in req.split(b"\r\n") if l.lower().startswith(b"sec-websocket-key")][0]
    except Exception as ex:
        log("BAD HANDSHAKE %r" % ex); c.close(); continue
    acc = base64.b64encode(hashlib.sha1(key + b"258EAFA5-E914-47DA-95CA-C5AB0DC85B11").digest()).decode()
    c.sendall(("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: %s\r\n\r\n" % acc).encode())
    log("CONNECTED")

    def send(obj, c=c):
        c.sendall(frame(json.dumps(obj)))

    send(auth())
    buf = b""
    alive = True
    while alive and time.time() < end:
        r, _, _ = select.select([c], [], [], 0.25)
        if not r: continue
        try:
            d = c.recv(65536)
        except Exception:
            d = b""
        if not d: break
        buf += d
        frames, buf = parse(buf)
        for op, payload in frames:
            if op == 8: alive = False; break
            if op == 9: c.sendall(bytes([0x8A, len(payload)]) + payload); continue
            if op == 1:
                try: handle(json.loads(payload.decode("utf-8")), send)
                except Exception as ex: log("ERR %r" % ex)
    log("DISCONNECTED")
    try: c.close()
    except Exception: pass
log("END")
