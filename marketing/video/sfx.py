import numpy as np, soundfile as sf
SR=48000; DUR=35.2
out=np.zeros(int(SR*DUR))
rng=np.random.default_rng(7)
def add(sig,t,g=1.0):
    i=int(t*SR); n=min(len(sig),len(out)-i); out[i:i+n]+=sig[:n]*g
def env(n,a=0.005,r=0.2):
    t=np.arange(n)/SR; e=np.minimum(1,t/a)*np.exp(-t/r); return e
def boom(d=0.9):
    n=int(SR*d); t=np.arange(n)/SR
    f=110*np.exp(-t*6)+40; ph=2*np.pi*np.cumsum(f)/SR
    return np.sin(ph)*env(n,0.002,0.35)
def whoosh(d=0.45,up=True):
    n=int(SR*d); x=rng.standard_normal(n)
    # полосовой фильтр с плавающей частотой (простая реализация через однополюсные фильтры)
    y=np.zeros(n); lp=0; 
    fs=np.linspace(400,4000,n) if up else np.linspace(4000,400,n)
    for i in range(n):
        a=np.exp(-2*np.pi*fs[i]/SR); lp=a*lp+(1-a)*x[i]; y[i]=lp
    hp=y-np.convolve(y,np.ones(40)/40,'same')
    w=np.sin(np.linspace(0,np.pi,n))**2
    return hp*w*3
def pop(f=900,d=0.08):
    n=int(SR*d); t=np.arange(n)/SR
    return np.sin(2*np.pi*f*t*(1-t*3))*env(n,0.001,0.03)
def tick(): return pop(1800,0.04)
def chime():
    n=int(SR*1.6); t=np.arange(n)/SR; s=np.zeros(n)
    for k,f in enumerate([659.25,830.6,987.8,1318.5]):
        d=int(k*0.07*SR); s[d:]+=np.sin(2*np.pi*f*t[:n-d])*env(n-d,0.003,0.5)*0.5
    return s
def buzz(d=0.35):
    n=int(SR*d); t=np.arange(n)/SR
    return np.sign(np.sin(2*np.pi*110*t))*0.25*env(n,0.003,0.15)
def riser(d=1.0):
    n=int(SR*d); t=np.arange(n)/SR
    f=300+900*(t/d)**2; ph=2*np.pi*np.cumsum(f)/SR
    return np.sin(ph)*(t/d)*0.35
# эмбиент: тихий пад
t=np.arange(len(out))/SR
pad=sum(np.sin(2*np.pi*f*t+ i) for i,f in enumerate([55,82.4,110,164.8]))*0.018
pad*=0.6+0.4*np.sin(2*np.pi*t/8)
pulse=np.zeros_like(t); bpm=100; 
for k in np.arange(0.0,DUR,60/bpm):
    if 3.3<k<32.4: add_k=int(k*SR); n=int(0.25*SR); seg=boom(0.25)*0.22; pulse[add_k:add_k+n]+=seg[:max(0,min(n,len(pulse)-add_k))]
out+=pad+pulse
add(boom(),0.0,0.9)
for tt in [3.4,6.0,10.35,13.2,16.75,22.4,28.7,32.45]: add(whoosh(),tt-0.2,0.5)
for i in range(6): add(pop(700+i*120),3.7+i*0.28,0.35)
for tt in [24.2,25.0,25.8]: add(tick(),tt,0.5)
add(pop(500,0.12),27.6,0.7)
add(buzz(),21.3,0.4)
add(riser(1.0),29.3,0.6)
for k in range(20): add(tick(),29.3+k*0.05,0.12)
add(chime(),30.3,0.45)
add(pop(1200,0.1),33.0,0.4)
out=np.tanh(out*1.2)*0.8
sf.write('sfx.wav',out.astype(np.float32),SR)
print('ok')
