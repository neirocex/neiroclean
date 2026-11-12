import sherpa_onnx, soundfile as sf, json, sys
d="asr/sherpa-onnx-nemo-transducer-giga-am-v2-russian-2025-04-19/"
r=sherpa_onnx.OfflineRecognizer.from_transducer(encoder=d+"encoder.int8.onnx",decoder=d+"decoder.onnx",joiner=d+"joiner.onnx",tokens=d+"tokens.txt",model_type="nemo_transducer",num_threads=4)
a,sr=sf.read("video/voice16.wav",dtype="float32")
# по кускам между паузами, чтобы модель не теряла длинное аудио
segs=[(0,1.85),(1.85,3.2),(3.2,5.95),(5.95,10.3),(10.3,13.15),(13.15,16.6),(16.6,19.8),(19.8,28.6),(28.6,32.45),(32.45,35.01)]
out=[]
for s,e in segs:
    st=r.create_stream(); st.accept_waveform(sr,a[int(s*sr):int(e*sr)]); r.decode_stream(st)
    res=st.result
    toks=[(t, s+ts) for t,ts in zip(res.tokens,res.timestamps)]
    out.append({"s":s,"e":e,"text":res.text,"toks":toks})
    print(f"{s:6.2f}-{e:6.2f} {res.text}")
json.dump(out,open("video/asr.json","w"),ensure_ascii=False)
