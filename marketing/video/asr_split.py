# Распознаёт wav (16 кГц) кусками между короткими паузами, собирает слова с таймкодами.
# python3 asr_split.py work/v1.wav work/v1.json
import sherpa_onnx, soundfile as sf, numpy as np, json, sys
src, dst = sys.argv[1], sys.argv[2]
d = "asr/sherpa-onnx-nemo-transducer-giga-am-v2-russian-2025-04-19/"
r = sherpa_onnx.OfflineRecognizer.from_transducer(encoder=d+"encoder.int8.onnx", decoder=d+"decoder.onnx",
    joiner=d+"joiner.onnx", tokens=d+"tokens.txt", model_type="nemo_transducer", num_threads=4)
a, sr = sf.read(src, dtype="float32")
# энергия по 20 мс, ищем паузы >= 0.25 с
hop = int(sr*0.02); n = len(a)//hop
en = np.array([np.sqrt(np.mean(a[i*hop:(i+1)*hop]**2)) for i in range(n)])
thr = max(0.008, np.percentile(en, 20)*1.5)
quiet = en < thr
cuts = [0.0]; i = 0
while i < n:
    if quiet[i]:
        j = i
        while j < n and quiet[j]: j += 1
        if (j-i)*0.02 >= 0.25: cuts.append((i+j)/2*0.02)
        i = j
    else: i += 1
cuts.append(len(a)/sr)
# склеиваем куски так, чтобы каждый был 2..9 с
segs = []; s = cuts[0]
for c in cuts[1:]:
    if c - s >= 2.0 or c == cuts[-1]:
        segs.append((s, c)); s = c
merged = []
for s, e in segs:
    if merged and (e - merged[-1][0]) <= 9 and (merged[-1][1]-merged[-1][0]) < 2.0:
        merged[-1] = (merged[-1][0], e)
    else: merged.append((s, e))
words = []; texts = []
for s, e in merged:
    st = r.create_stream(); st.accept_waveform(sr, a[int(s*sr):int(e*sr)]); r.decode_stream(st)
    res = st.result; texts.append(f"{s:6.2f}-{e:6.2f} {res.text}")
    cur = None
    for tk, ts in zip(res.tokens, res.timestamps):
        t = s + ts
        if tk.startswith("▁") or tk == " " or cur is None:
            ch = tk.replace("▁", "").strip()
            if cur and cur["w"]: words.append(cur)
            cur = {"w": ch, "s": t, "e": t+0.08}
            if tk.strip() in ("", "▁"): cur["w"] = ""
        else:
            cur["w"] += tk; cur["e"] = t+0.08
    if cur and cur["w"]: words.append(cur)
for w in words:
    w["s"] = round(w["s"], 3); w["e"] = round(w["e"], 3)
print("\n".join(texts))
json.dump(words, open(dst, "w"), ensure_ascii=False)
print(len(words), "слов")
