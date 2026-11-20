from pathlib import Path
import subprocess, json, urllib.request, tarfile
import numpy as np
import imageio_ffmpeg
import sherpa_onnx

model_name = "sherpa-onnx-nemo-transducer-giga-am-v2-russian-2025-04-19"
folder = Path(model_name)
if not folder.exists():
    urllib.request.urlretrieve("https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/" + model_name + ".tar.bz2", "model.tar.bz2")
    with tarfile.open("model.tar.bz2") as archive:
        archive.extractall(".", filter="data")
recognizer = sherpa_onnx.OfflineRecognizer.from_transducer(
    encoder=str(folder/"encoder.int8.onnx"), decoder=str(folder/"decoder.onnx"),
    joiner=str(folder/"joiner.onnx"), tokens=str(folder/"tokens.txt"),
    model_type="nemo_transducer", num_threads=4)
raw = subprocess.check_output([imageio_ffmpeg.get_ffmpeg_exe(),"-v","error","-i","voice.mp3","-ac","1","-ar","16000","-f","f32le","-"])
samples = np.frombuffer(raw,dtype="<f4")
stream = recognizer.create_stream()
stream.accept_waveform(16000,samples)
recognizer.decode_stream(stream)
result = stream.result
print("TRANSCRIPT",result.text,flush=True)
words=[]
buffer=""
start=0
for token,time in zip(result.tokens,result.timestamps):
    for char in token.replace("▁"," "):
        if char.isspace():
            if buffer: words.append([buffer,round(start,3)])
            buffer=""
        elif not char.startswith("<"):
            if not buffer: start=float(time)
            buffer+=char
if buffer: words.append([buffer,round(start,3)])
if len(words)<15:
    raise RuntimeError("Recognizer returned insufficient word timestamps")
groups=[]
for i in range(0,len(words),3):
    group=words[i:i+3]
    groups.append([group[0][1],group])
duration=len(samples)/16000+.3
def find(fragment,fallback):
    return next((t for word,t in words if fragment in word),fallback*duration/32)
anchors=[
 [6.9,find("свободно",6.9)],
 [8.95,find("снес",8.95)],
 [10.6,find("хватает",10.6)],
 [11.4,find("открыва",11.4)],
 [16.4,find("забы",16.4)],
 [21.8,find("теперь",21.8)],
 [23.6,find("месте",23.6)],
 [25.1,find("хочешь",25.1)]
]
if any(a[1]>=b[1] for a,b in zip(anchors,anchors[1:])):
    anchors=[]
Path("timing.json").write_text(json.dumps({"anchors":anchors,"captions":groups},ensure_ascii=False),encoding="utf-8")
print("TIMELINE_JSON",json.dumps({"words":words,"anchors":anchors},ensure_ascii=False),flush=True)
