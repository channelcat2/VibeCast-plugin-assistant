"""
A stand-in for the services, for tests on this PC: it answers like Claude, ChatGPT, Grok or Gemini, with lines written here, and calls the real tools
of the assistant. Nothing leaves the PC, and no key is needed.

  python tools/standin.py 8099 [folder for what was asked]
  VIBECAST_ASSISTANT=http://127.0.0.1:8099
"""
import base64, json, os, re, sys, time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

FOLDER = sys.argv[2] if len(sys.argv) > 2 else None
count = 0

def plan(words, results):
    """What it does next: ("say", text) and ("call", name, input), from what was asked and what came back so far."""
    w = words.lower()
    ids = [(json.loads(r) if r.startswith("[") else []) for r in results]
    pick = lambda n, k=6: [{"id": p["id"], "why": WHY[i % len(WHY)]} for i, p in enumerate(ids[n][:k])] if len(ids) > n else []
    if "error" in w: return [("fail",)]
    if "slow" in w: time.sleep(12)
    if ", never mind" in w: # What VibeCast itself is not sure of.
        return [("say", "cancel | yes")] if "they want a pack of this" in w else [("call", "never_mind", {})]
    if "what was found:" in w:
        # As the real one is asked to: shorts are shorts, static is nothing, and what everybody quotes comes first.
        found = re.findall(r"^(\d+)\. (.*)$", w.split("what was found:")[1], re.M); two = "\n2. " in w.split("what was found:")[0]
        shorts = [n for n, t in found if "short film" in t and "reaction" not in t]; bad = [n for n, t in found if n not in shorts and not re.search("static|white noise|reaction", t)]
        shorts.sort(key=lambda n: "oscar" not in dict(found)[n]); bad.sort(key=lambda n: "friday" not in dict(found)[n])
        great = [f"great | {n} | Won an Oscar" for n in shorts if "oscar" in dict(found)[n]] + [f"great | {bad[0]} | Everybody still sings it"] if bad else []
        return [("say", "\n".join([f"group | 1 | {', '.join(bad)}"] + ([f"group | 2 | {', '.join(shorts)}"] if two else []) + great))]
    if "they want a pack of this" in w and "terrible" in w:
        parts = "%" in w
        return [("say", "name | Trash and treasure\n" + ("group | Terrible videos | 90 | common | uncommon\n" if parts else "") + "video | worst music video ever | best | any\nvideo | terrible local commercials | best | any\n" + ("group | Acclaimed shorts | 10 | epic | legendary\nvideo | oscar winning short film | best | any\n" if parts else ""))]
    if "they want a pack of this" in w:
        return [("say", "name | Heists of the nineties\nfilm | Heat | 1995 | two men who can't stop\nfilm | Ronin | 1998 | the best car chases\nfilm | Jackie Brown | 1997 | everybody fools everybody\nfilm | The Usual Suspects | 1995 | who is it\nfilm | Out of Sight | 1998 | a thief and a marshal\nfilm | Entrapment | 1999 | lasers\nvideo | bank heist scene | best | short\n")]
    if re.match(r"1 \| ", words): return [("say", "\n".join(f"{i + 1} | 0.7 0.4" for i in range(len(words.splitlines()))))] # Places in pictures.
    if "all of the subtitles:" in w: # Read before it begins, for the rules.
        return [("say", "name | Read ahead\nrule | Somebody says subtitle | Take a sip | 🍺 | subtitle | count: sips\nrule | A door slams | Take two sips | 🚪 |\ncomes | 0:00:31 | 2 | The door of the hut\ncomes | 0:00:52 | 2 | The gate\nscene | 0:01:00 | Something happens")]
    if "write popups from" in w:
        # One of each kind on the lines that are there, which is much denser than a real one.
        lines = re.findall(r"^(\d+:\d\d:\d\d) (.+)$", words.split("The subtitles:")[1], re.M) if "The subtitles:" in words else []
        kinds = ["rule | 1 | it happened again"] * ("a game to play" in w) + ["fact | 🎬 | Did you know | This scene was shot in a single night, in the rain."] * ("facts" in w) + ["difference | 🔀 | A quiet door | He opens the door himself | She holds it shut"] * ("another version" in w) + ["fact | 🌙 | Look there | That moon is a painting. | effect: circle | at: the moon"] + ["count | 1 | 2"] * ("what is counted" in w and "1. bells: (heard)" not in w)
        return [("say", "\n".join(f"{t} | {kinds[i % len(kinds)]}" for i, (t, _) in enumerate(lines)) or "none")]
    if "what they want:" in w: return [("say", "? | It was shot in a single night.")] # What is looked up for popups.
    if "fireworks" in w: return [("call", "popup_now", {"effect": "fireworks", "sound": "fanfare", "emoji": "🎆"})] if not results else [("say", results[-1][:200])]
    if "in the picture" in w: return [("call", "look_at_picture", {})] if not results else [("say", "It says: " + results[-1][:200])]
    if "only facts" in w or "make them rarer" in w:
        return [("call", "popups", {"change": True, **({"amount": "few"} if "rarer" in w else {"about": "facts", "wish": "Only facts about the music", "amount": "many"}), "say": "Changed."})] if not results else [("say", results[-1][:200])]
    if "tally" in w: return [("call", "popups", {"about": "tally", "title": "Tally", "wish": "Count the bells", "counts": [{"name": "Bells", "emoji": "🔔", "words": ["bell", "subtitle"], "goal": 5}], "say": "I'm counting."})] if not results else [("say", results[-1][:200])]
    if "drinking game for" in w or "drinking game, asks" in w:
        # As a model does that takes the film for one that has to be started, or that asks which one is meant.
        film = re.search("watching “(.*?)”", w); film = film.group(1) if film else "nothing"
        if "have just chosen" not in w:
            if "asks" in w: return [("say", "Is this the one you mean?"), ("call", "show", {"title": "This one?", "picks": [{"find": film, "kind": "film", "why": "It is on"}]})] if not results else [("say", results[-1][:200])]
            if len(results) == 1: return [("call", "open", {"find": film, "kind": "film", "how": "play", "asked": False})]
            if results: return [("say", results[-1][:200])]
        elif results: return [("say", results[-1][:200])]
        return [("call", "popups", {"about": "game", "title": "Drinking game", "next": "have just chosen" not in w, "counts": [{"name": "Sips", "emoji": "🍺"}], "wish": "A drinking game", "rules": [{"when": "Somebody says a number", "do": "Take a sip", "emoji": "🍺", "words": ["one", "two", "subtitle"], "count": "Sips"}]})]
    if "drinking game" in w:
        rules = [{"when": "Somebody says a number", "do": "Take a sip", "emoji": "🍺", "words": ["1", "2", "3", "10", "one", "two", "subtitle"], "count": "Sips", "effect": "confetti", "sound": "gulp"}, {"when": "Somebody walks out", "do": "Take two sips", "emoji": "🚪"}, {"when": "The music swells", "do": "Clink glasses", "emoji": "🥂"}]
        return [("call", "popups", {"about": "game", "title": "Drinking game", "counts": [{"name": "Sips", "emoji": "🍺", "goal": 5}], "wish": "A drinking game", "amount": "many", "rules": rules, "say": "Glasses ready? The rules come up first."})] if not results else [("say", results[-1][:200])]
    if "different from" in w or "facts while" in w:
        return [("call", "popups", {"about": "differences" if "different" in w else "facts", "title": "Series and film", "wish": w.splitlines()[-1], "amount": "many", "here": "In the series", "there": "In the film", "say": "All right, I'll point it out as you watch."})] if not results else [("say", results[-1][:200])]
    if "stop the popups" in w: return [("call", "popups", {"stop": True})] if not results else [("say", "Done, no more popups.")]
    if "looked it up as a title" in w: return [("say", "The first one is it, and it's in your library.")]
    if "in twitch)" in w or "in twitch," in w:
        return [("call", "search_app", {"app": "Twitch", "words": w.splitlines()[-1] if "\n" in w else w, "asked": False})] if not results else [("say", results[0][:200])]
    if "upgrade all" in w:
        return [("call", "prepare_downloads", {"person": "Somebody", "to": "4k"})] if not results else [("say", results[0][:300])]
    if "downloads" in w:
        return [("call", "downloads", {})] if not results else [("say", results[0][:300])]
    if "i saw lately" in w:
        # A film from a list, which is not the one in the library: "the scene of 1408 with water that i saw lately".
        t, s = w.split("scene of ")[1].split(" that i saw")[0].split(" with ")
        if not results: return [("call", "recently_watched", {"words": t})]
        return [("call", "open", {"id": ids[0][0]["id"], "how": "play", "asked": True, "scene": [s], "at": "0:00:30"})] if len(results) == 1 and ids[0] else [("say", results[-1][:200])]
    if "none of that is the scene" in w:
        return [("call", "scenes", {})] if not results else [("call", "go_to", {"say": "Let's try this one.", "at": "0:00:05"})] if len(results) == 1 else [("say", results[-1][:200])]
    if "hits the wall" in w:
        # It first wants to open only the page, as real ones do, and gives the year in which the film really came out.
        page = {"find": "1408", "kind": "film", "year": 2007, "how": "page", "asked": True}
        return [("call", "open", page)] if not results else [("call", "open", {**page, "at": "0:00:30", "scene": ["41"]})] if len(results) == 1 else [("call", "open", {"id": re.search(r"with id (\S+) and", results[1])[1], "how": "page", "asked": True, "at": "0:00:30"})] if len(results) == 2 and "with id" in results[1] else [("say", results[-1][:200])]
    if "quiet scene" in w:
        # Only one of the words is in it, so it is asked to read all of it, and isn't sure even then.
        first = {"find": "1408", "kind": "film", "year": 2007, "how": "play", "asked": True, "scene": ["41", "gong", "tower", "hammer"]}
        return [("call", "open", first)] if not results else [("call", "open", {"id": re.search(r"with id (\S+) and", results[0])[1], "how": "play", "asked": True, "at": "0:00:10", "sure": False, "others": ["0:00:45"]})] if len(results) == 1 else [("say", results[-1][:200])]
    if "part of" in w:
        # "show me the part of salt with 41": the title, then what is said there.
        t, s = w.split("part of")[1].split(" with ")
        s, _, at = s.partition(" around ")
        return [("call", "open", {"find": t.strip(), "how": "play", "asked": True, "say": "Here is that part.", "scene": [s.strip(" .?!")], **({"at": at.strip()} if at else {}), **({"kind": "video"} if "video" in t else {}), **({"kind": "film", "year": int(t.strip()[-4:]), "find": t.strip()[:-5]} if t.strip()[-4:].isdigit() else {})})] if not results else [("say", results[-1][:200])]
    if "lamps" in w:
        return [("call", "open", {"find": "A Thousand Lanterns", "kind": "film", "how": "play", "asked": "play" in w, "say": "That's A Thousand Lanterns. Enjoy!"})] if not results else [("say", "A Thousand Lanterns isn't here, I'm afraid.")]
    if "take me back" in w:
        return [("call", "go_to", {"say": "Back to where you were.", "back": True})] if not results else [("say", "I couldn't go back.")]
    if "skip to" in w:
        if not results: return [("call", "scenes", {"words": [w.split()[-1].strip(".?!")]})]
        if not results[0].startswith("{"): return [("say", "I can't see what's on, so I can't find that scene.")]
        lines = [l for l in (json.loads(results[0]).get("said") or "").splitlines() if w.split()[-1].strip(".?!") in l.lower()]
        return [("call", "go_to", {"say": "This is where it's said. Here we go.", "at": lines[0].split()[0]})] if lines else [("say", "I can't find that scene.")]
    if "quality" in w:
        if not results: return [("call", "player", {})]
        if not results[0].startswith("{"): return [("say", "I can't see what's on.")]
        p = json.loads(results[0]); q = next((c for c in p["choices"] if c["what"] == "Quality"), None); best = q and next(o for o in q["options"] if o != "Auto")
        if q and len(results) == 1: return [("call", "set_player", {"what": "Quality", "to": best})]
        return [("say", f"It was {q['now']}, so I raised it to {best}." if q else f"This is as good as it gets: {p['facts'].get('Picture')}, {p['facts'].get('Dynamic range')}.")]
    if "watching" in w or "who is" in w or "did they" in w or "so far" in w:
        if not results: return [("call", "on_screen", {"said": "all" if "so far" in w else "now"})]
        if not results[0].startswith("{"): return [("say", "I can't see what's on. Which title is it?")]
        on = json.loads(results[0]); lines = (on.get("said") or on.get("about_said") or "").splitlines()
        return [("say", f"That's {on.get('title')}{', with ' + on['cast'][0] if on.get('cast') else ''}. The last thing they said was: {lines[-1] if lines else 'nothing'}")]
    if "last week" in w:
        if not results: return [("call", "recently_watched", {"kind": "series", "since_days": 14, "until_days": 5, "most": 5})]
        if not results[0].startswith("["): return [("say", results[0])]
        s = json.loads(results[0]); return [("say", f"That was **{s[0]['title']}** on {s[0]['where']}, {s[0]['watched_days_ago']} days ago. {s[0].get('detail', '')}"), ("call", "show", {"title": "Watched last week", "picks": pick(0, 5)})]
    if "like what i" in w:
        if not results: return [("call", "recently_watched", {})]
        return [("say", "I can't see what you've watched, so here is my best guess without it. Tell me one title you loved and I'll do better.")]
    if "christmas" in w or "vibe" in w:
        if not results:
            return [("search", "best christmas films 2026"), ("call", "find", {"words": "cozy fireplace 4k 3 hours", "kind": "video"}), ("call", "find", {"words": "christmas jazz music", "kind": "video"}),
                    ("call", "suggest", {"genre": "Christmas", "most": 8}), ("call", "find", {"words": "snow", "kind": "game"})]
        out = [("say", "Let's make it **properly Christmas**. Start the fireplace and leave it on while you decide, then settle in with a film. I'd go with the first one: it's warm, funny and just long enough.")]
        rows = [("Set the mood", pick(0, 3) + pick(1, 3)), ("Films for tonight", pick(2, 8)), ("Or play something", pick(3, 5))]
        rows = [r for r in rows if r[1]]
        for i, (t, p) in enumerate(rows):
            out.append(("call", "show", {"title": t, "picks": p, **({"replies": ["Something shorter", "Only for kids", "More music"]} if i == len(rows) - 1 else {})}))
        return out
    if not results: return [("call", "suggest", {"light": 0.8, "think": -0.5, "most": 10, **({"kind": "film", "most_minutes": 120} if "film" in w or "two hours" in w or "shorter" in w else {})})]
    return [("say", "Something light, then. These are all easy to like, and none of them needs your whole attention."), ("call", "show", {"title": "Easy to like", "picks": pick(0, 8), "replies": ["Something older", "Only from my library"]})]

def heard(content):
    """The words of a question, and that a recording came with it, which is kept beside what was asked."""
    if isinstance(content, str): return content
    for c in content:
        data = c.get("data") or c.get("audio_url", "").partition("base64,")[2]
        if data and FOLDER: open(os.path.join(FOLDER, f"{count:03}.wav"), "wb").write(base64.b64decode(data))
    return " ".join(c.get("text", "") for c in content)

WHY = ["Warm, funny and just long enough", "The one everybody comes back to", "Quiet and beautiful", "Sharper than you remember", "Good with half an eye on it", "A small one that few people know"]

class Standin(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    def log_message(self, *a): pass
    def send(self, o, event=None):
        s = (f"event: {event}\n" if event else "") + f"data: {json.dumps(o)}\n\n"
        self.wfile.write(s.encode()); self.wfile.flush()
    def pieces(self, text):
        for p in re.findall(r"\S+\s*", text): time.sleep(0.035 if len(text) < 400 else 0.004); yield p

    def videos(self, query):
        """In place of YouTube (VIBECAST_YOUTUBE), with the noise that a real search has."""
        if "short film" in query: names = [("Color TV Static White Noise", "Sleep Sounds", "41M views"), ("The Phone Call, short film with an Oscar", "Shorts", "2.1M views"), ("Two Strangers, short film", "Festival", "310K views"), ("Reaction to an Oscar short film", "Reacts", "90K views"), ("The Last Lamp, short film", "Student Films", "12K views"), ("Salt, animated short film", "Studio", "800K views")]
        elif "commercial" in query: names = [(f"Terrible local commercial number {i}", "Channel 6", f"{i * 7}K views") for i in range(1, 15)]
        else: names = [("10 hours of TV static", "Noise", "9M views"), ("Friday, the worst music video ever", "Rebecca", "170M views")] + [(f"Bad music video number {i}", "Anybody", f"{i * 3}K views") for i in range(1, 16)]
        import hashlib
        items = [{"videoRenderer": {"videoId": hashlib.md5(t.encode()).hexdigest()[:11], "title": {"runs": [{"text": t}]}, "ownerText": {"runs": [{"text": c}]}, "lengthText": {"simpleText": "3:20"}, "shortViewCountText": {"simpleText": v}, "publishedTimeText": {"simpleText": "9 years ago"}}} for t, c, v in names]
        out = json.dumps({"contents": items}).encode()
        self.send_response(200); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(out))); self.end_headers(); self.wfile.write(out)

    def do_POST(self):
        global count
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        if "youtubei" in self.path: return self.videos(body["query"])
        count += 1
        if FOLDER:
            os.makedirs(FOLDER, exist_ok=True)
            json.dump(body, open(os.path.join(FOLDER, f"{count:03}.json"), "w", encoding="utf-8"), indent=1, ensure_ascii=False)
        words, results = {"messages": self.claude_past, "responses": self.openai_past, "interactions": self.gemini_past}[self.path.split("?")[0].rsplit("/", 1)[-1]](body)
        # As the real one: a group without a tool in it is refused.
        if any(t.get("type") == "namespace" and not t["tools"] for t in body.get("tools", [])):
            return self.refuse(400, {"error": {"type": "invalid_request_error", "code": "empty_array", "param": "tools[0].tools", "message": "Invalid 'tools[0].tools': empty array."}})
        do = plan(words, results)
        if any("say" in t.get("input_schema", {}).get("properties", {}) for t in body.get("tools", [])) and any(d[:2] == ("call", "show") for d in do):
            # The words go along with the first row, where the assistant asks for that.
            text = next((d[1] for d in do if d[0] == "say"), ""); do = [d for d in do if d[0] != "say"]
            i = next(i for i, d in enumerate(do) if d[:2] == ("call", "show")); do[i] = ("call", "show", {"say": text, **do[i][2]})
        if do == [("fail",)]:
            return self.refuse(529, {"type": "error", "error": {"type": "overloaded_error", "message": "Overloaded"}})
        self.send_response(200); self.send_header("Content-Type", "text/event-stream"); self.send_header("Connection", "close"); self.end_headers(); self.close_connection = True
        time.sleep(0.9)
        try: {"messages": self.claude, "responses": self.openai, "interactions": self.gemini}[self.path.split("?")[0].rsplit("/", 1)[-1]](body, do)
        except (ConnectionError, BrokenPipeError): print("stopped by the other side", flush=True)

    def refuse(self, status, body):
        b = json.dumps(body).encode()
        self.send_response(status); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)

    # ---- Claude ----
    def claude_past(self, b):
        words, results = "", []
        for m in b["messages"]:
            if m["role"] != "user": continue
            c = m["content"] if isinstance(m["content"], list) else [{"type": "text", "text": m["content"]}]
            for x in c:
                if x["type"] == "text" and c[c.index(x) + 1:c.index(x) + 2] != [] and c[c.index(x) + 1]["type"] == "image": continue # What a picture is of.
                if x["type"] == "text": words, results = x["text"], []
                elif x["type"] == "tool_result": results.append(x["content"] if isinstance(x["content"], str) else "".join(t.get("text", "") for t in x["content"]))
        return words, results
    def claude(self, b, do):
        e = lambda t, **k: self.send({"type": t, **k}, t)
        e("message_start", message={"id": f"msg_{count}", "type": "message", "role": "assistant", "model": b["model"], "content": [], "stop_reason": None, "stop_sequence": None, "usage": {"input_tokens": 10, "output_tokens": 1}})
        i = 0
        e("content_block_start", index=i, content_block={"type": "thinking", "thinking": "", "signature": ""})
        e("content_block_delta", index=i, delta={"type": "signature_delta", "signature": f"sig{count}"}); e("content_block_stop", index=i); i += 1
        for n, d in enumerate(do):
            if d[0] == "say":
                e("content_block_start", index=i, content_block={"type": "text", "text": ""})
                for p in self.pieces(d[1]): e("content_block_delta", index=i, delta={"type": "text_delta", "text": p})
            elif d[0] == "search": continue
            else:
                e("content_block_start", index=i, content_block={"type": "tool_use", "id": f"toolu_{count}_{n}", "name": d[1], "input": {}, "caller": {"type": "direct"}})
                s = json.dumps(d[2])
                for k in range(0, len(s), 40): e("content_block_delta", index=i, delta={"type": "input_json_delta", "partial_json": s[k:k + 40]})
            e("content_block_stop", index=i); i += 1
        e("message_delta", delta={"stop_reason": "tool_use" if any(d[0] == "call" for d in do) else "end_turn", "stop_sequence": None}, usage={"output_tokens": 50})
        e("message_stop")

    # ---- ChatGPT and Grok ----
    def openai_past(self, b):
        words, results = "", []
        for x in b["input"]:
            if x.get("role") == "user": words, results = heard(x["content"]), []
            elif x.get("type") == "function_call_output": results.append(x["output"])
        return words, results
    def openai(self, b, do):
        grouped = any(t["type"] == "namespace" for t in b.get("tools", []))
        items = [{"type": "reasoning", "id": f"rs_{count}", "summary": [], "encrypted_content": "abc"}]
        for n, d in enumerate(do):
            if d[0] == "say":
                self.send({"type": "response.output_item.added", "output_index": n, "item": {"type": "message", "role": "assistant", "content": []}})
                for p in self.pieces(d[1]): self.send({"type": "response.output_text.delta", "delta": p})
                items.append({"type": "message", "id": f"m_{count}_{n}", "role": "assistant", "content": [{"type": "output_text", "text": d[1], "annotations": []}]})
            elif d[0] == "search":
                items.append({"type": "web_search_call", "id": f"ws_{count}", "status": "completed", "action": {"type": "search", "query": d[1]}})
                self.send({"type": "response.output_item.added", "output_index": n, "item": {"type": "web_search_call"}}); time.sleep(0.6)
            else: items.append({"type": "function_call", "id": f"fc_{count}_{n}", "call_id": f"call_{count}_{n}", "name": d[1], "arguments": json.dumps(d[2]), **({"namespace": "vibecast"} if grouped else {})})
        for n, it in enumerate(items): self.send({"type": "response.output_item.done", "output_index": n, "item": it})
        self.send({"type": "response.completed", "response": {"status": "completed", "output": items}})

    # ---- Gemini ----
    def gemini_past(self, b):
        words, results = "", []
        for x in b["input"]:
            if x["type"] == "user_input": words, results = heard(x["content"]), []
            elif x["type"] == "function_result": results.append(x["result"][0]["text"])
        return words, results
    def gemini(self, b, do):
        e = lambda t, **k: self.send({**k, "event_type": t}, t)
        e("interaction.created", interaction={"id": "v1", "status": "in_progress"})
        i = 0
        e("step.start", index=i, step={"type": "thought"}); e("step.delta", index=i, delta={"type": "thought_signature", "signature": f"sig{count}"}); e("step.stop", index=i); i += 1
        for n, d in enumerate(do):
            if d[0] == "say":
                e("step.start", index=i, step={"type": "model_output"})
                for p in self.pieces(d[1]): e("step.delta", index=i, delta={"type": "text", "text": p})
            elif d[0] == "search":
                e("step.start", index=i, step={"type": "google_search_call", "id": f"s{count}", "signature": ""}); e("step.delta", index=i, delta={"type": "google_search_call", "signature": "x", "arguments": {"queries": [d[1]]}})
            else:
                e("step.start", index=i, step={"type": "function_call", "id": f"f{count}_{n}", "name": d[1], "arguments": {}}); e("step.delta", index=i, delta={"type": "arguments_delta", "arguments": json.dumps(d[2])})
            e("step.stop", index=i); i += 1
        e("interaction.completed", interaction={"id": "v1", "status": "requires_action" if any(d[0] == "call" for d in do) else "completed"})
        self.send_done = True

ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1])), Standin).serve_forever()
