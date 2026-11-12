# Укорачивает паузы в озвучке. python3 trim_pauses.py in.wav out.wav [порог_дБ] [макс_пауза_с]
import numpy as np, soundfile as sf, sys
src, dst = sys.argv[1], sys.argv[2]
thr_db = float(sys.argv[3]) if len(sys.argv) > 3 else -32
keep = float(sys.argv[4]) if len(sys.argv) > 4 else 0.2
a, sr = sf.read(src, dtype="float32")
mono = a if a.ndim == 1 else a.mean(1)
hop = int(sr * 0.01)
n = len(mono) // hop
db = np.array([20*np.log10(np.sqrt(np.mean(mono[i*hop:(i+1)*hop]**2))+1e-9) for i in range(n)])
quiet = db < thr_db
# паузы длиннее keep+0.05 сжимаем до keep, края — до 0.1 с
cuts = []; i = 0
while i < n:
    if quiet[i]:
        j = i
        while j < n and quiet[j]: j += 1
        d = (j - i) * 0.01
        edge = i == 0 or j == n
        target = 0.1 if edge else keep
        if d > target + 0.05:
            if i == 0: cuts.append((0, (j*0.01) - target))
            elif j == n: cuts.append((i*0.01 + target, n*0.01))
            else:
                mid = (i + j) / 2 * 0.01
                cuts.append((mid - (d - target)/2, mid + (d - target)/2))
        i = j
    else: i += 1
fade = int(sr * 0.008)
out = []; pos = 0; mp = []  # mp: (исходное время, новое время) для справки
for s, e in cuts:
    seg = a[int(pos*sr):int(s*sr)].copy()
    if len(seg) > 2*fade:
        r = np.linspace(0, 1, fade); seg[:fade] *= r[:, None] if seg.ndim > 1 else r; seg[-fade:] *= (r[::-1][:, None] if seg.ndim > 1 else r[::-1])
    out.append(seg); pos = e
out.append(a[int(pos*sr):])
res = np.concatenate(out)
sf.write(dst, res, sr)
print(f"{len(a)/sr:.2f} с → {len(res)/sr:.2f} с, сжато пауз: {len(cuts)}")
