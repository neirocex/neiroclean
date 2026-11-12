# Собирает scene_built.html для ролика N: общий стиль + сцена + слова субтитров.
# python3 build.py v1
import json, sys, re
v = sys.argv[1]
import os
wp = f"work/{v}.json" if os.path.exists(f"work/{v}.json") else f"work/{v}/w.json"
words = json.load(open(wp))
disp = json.load(open("subs.json"))[v].split()
assert len(disp) == len(words), (len(disp), len(words), list(zip([w["w"] for w in words], disp))[-10:])
out = []
for i, (w, d) in enumerate(zip(words, disp)):
    nxt = words[i+1]["s"] if i+1 < len(words) else w["e"] + 0.3
    e = min(nxt, max(w["e"] + 0.1, w["s"] + 0.15))
    if d == "_":
        out[-1]["e"] = e; continue
    out.append({"w": d, "s": w["s"], "e": round(e, 3)})
css = open("scenes/common.css").read() if not v.startswith("s") else ""
js = open("scenes/common.js").read()
body = open(f"scenes/{v}.html").read()
html = body.replace("/*__CSS__*/", css).replace("/*__COMMON__*/", js).replace("__WORDS__", json.dumps(out, ensure_ascii=False))
open("scene_built.html", "w").write(html)
print(v, len(out), "слов, конец речи", out[-1]["e"])
