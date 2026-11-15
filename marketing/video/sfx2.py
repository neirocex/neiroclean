# Синтез звуков по списку событий. python3 sfx2.py v1  → work/v1_sfx.wav
import numpy as np, soundfile as sf, sys
SR = 48000
rng = np.random.default_rng(7)
def env(n,a=0.005,r=0.2):
    t=np.arange(n)/SR; return np.minimum(1,t/a)*np.exp(-t/r)
def boom(d=0.9):
    n=int(SR*d); t=np.arange(n)/SR; f=110*np.exp(-t*6)+40
    return np.sin(2*np.pi*np.cumsum(f)/SR)*env(n,0.002,0.35)
def whoosh(d=0.45,up=True):
    n=int(SR*d); x=rng.standard_normal(n); y=np.zeros(n); lp=0
    fs=np.linspace(400,4000,n) if up else np.linspace(4000,400,n)
    for i in range(n):
        a=np.exp(-2*np.pi*fs[i]/SR); lp=a*lp+(1-a)*x[i]; y[i]=lp
    hp=y-np.convolve(y,np.ones(40)/40,'same')
    return hp*np.sin(np.linspace(0,np.pi,n))**2*3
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
    n=int(SR*d); t=np.arange(n)/SR; f=300+900*(t/d)**2
    return np.sin(2*np.pi*np.cumsum(f)/SR)*(t/d)*0.35
WH=whoosh(); BO=boom(); CH=chime(); BZ=buzz()

def ev(v):
    E=[]  # (звук, время, громкость)
    W=lambda ts,g=0.5:[E.append((WH,x-0.2,g)) for x in ts]
    P=lambda ts,f=800,g=0.35,step=0:[E.append((pop(f+i*step),x,g)) for i,x in enumerate(ts)]
    K=lambda ts,g=0.4:[E.append((tick(),x,g)) for x in ts]
    if v=='v1':
        dur,pulse=36.2,(3.5,32.9)
        E.append((BO,0.0,0.9)); W([3.55,10.62,18.15,29.0,32.95])
        P([1.0,1.25,1.5],600,0.4,150)
        P([6.24+i*0.32 for i in range(5)],700,0.35,100)
        E.append((riser(0.6),8.7,0.4)); E.append((pop(500,0.12),9.28,0.7))
        P([13.58,14.5,15.9],600,0.4,200); E.append((BZ,16.0,0.4))
        P([16.2,16.45,16.7],900,0.3,100); E.append((pop(500,0.12),17.17,0.6))
        P([20.3+i*0.17 for i in range(12)],700,0.2,60)
        E.append((boom(0.5),24.63,0.6)); E.append((boom(0.5),27.78,0.6))
        P([29.15,29.3,29.45],900,0.3,100); E.append((pop(400,0.12),30.4,0.8))
        E.append((riser(0.8),30.55,0.6)); K([30.55+k*0.04 for k in range(18)],0.12)
        E.append((CH,31.33,0.45)); E.append((pop(1200,0.1),33.65,0.4))
    if v=='v2':
        dur,pulse=45.5,(4.6,41.5)
        E.append((BO,0.0,0.9)); W([4.7,12.3,20.25,27.85,33.5,41.65])
        K([3.52+i*0.15 for i in range(4)],0.35)
        P([4.78,12.41,20.33,27.91],500,0.6)
        P([9.14,9.34,9.98,10.18],700,0.35,120); E.append((BZ,11.53,0.4))
        P([16.75+i*0.15 for i in range(5)],800,0.25,80); E.append((BZ,19.35,0.35))
        P([22.69,26.49,26.69],600,0.4,200)
        P([29.35,30.39,31.07],900,0.35,100)
        P([34.2+i*0.25 for i in range(6)],700,0.3,100)
        E.append((riser(0.9),36.8,0.5)); E.append((pop(500,0.12),37.7,0.6))
        K([39.26+i*0.12 for i in range(6)],0.4); E.append((CH,40.0,0.4))
        E.append((pop(1200,0.1),41.78,0.4))
    if v=='v3':
        dur,pulse=27.9,(2.0,24.4)
        E.append((BO,0.0,0.9)); E.append((riser(1.1),0.32,0.6)); K([0.32+k*0.06 for k in range(20)],0.12)
        E.append((CH,1.3,0.4)); E.append((boom(0.6),1.88,0.7)); E.append((pop(1400,0.1),4.6,0.5))
        W([6.1,13.3,19.85,24.5])
        P([6.2,8.48,10.95],700,0.45,150); E.append((CH,12.3,0.4))
        K([13.42+k*0.1 for k in range(16)],0.25)
        P([14.3+i*0.16 for i in range(6)],700,0.3,100)
        E.append((pop(500,0.12),16.42,0.5)); K([18.5+i*0.1 for i in range(3)],0.4)
        E.append((boom(0.6),19.85,0.6)); E.append((pop(800,0.1),20.32,0.4))
        K([21.6,22.0,22.3],0.5); E.append((riser(0.6),22.9,0.5))
        E.append((pop(1200,0.1),25.09,0.4))
    if v=='s1':
        dur,pulse=59.0,(5.0,49.0)
        E.append((BO,0.0,0.9)); P([0.05,0.17,0.29],600,0.4,150)
        W([1.35,10.08,13.48,17.8,22.9,32.3,41.2,45.29],0.45)
        E.append((boom(0.6),4.62,0.8)); E.append((boom(0.6),15.8,0.7)); E.append((boom(0.8),30.3,0.9))
        P([5.44,7.32],900,0.35); P([8.76+i*0.18 for i in range(4)],700,0.3,120)
        P([10.2,11.72],800,0.35,100); E.append((BZ,12.56,0.35))
        E.append((pop(500,0.12),18.48,0.5)); E.append((CH,21.55,0.4))
        P([23.96,24.8,25.64],800,0.35,100); E.append((pop(500,0.12),27.64,0.5)); E.append((CH,28.12,0.4))
        P([32.77,35.21,37.61],700,0.35,100); E.append((BZ,39.57,0.35)); E.append((BZ,44.61,0.4))
        E.append((pop(1200,0.1),45.05,0.5)); K([47.25,48.57],0.5)
        P([49.13,52.17],1000,0.4,200)
    if v=='p1':
        dur,pulse=91.8,(5.9,84.8)
        E.append((BO,0.0,0.9)); E.append((boom(0.6),0.08,0.6)); E.append((pop(500,0.12),3.0,0.6)); E.append((pop(700,0.1),4.6,0.5))
        W([5.85,11.95,15.15,20.8,34.5,45.4,52.55,59.05,70.85,74.5,79.7,84.8],0.45)
        E.append((pop(900,0.1),6.24,0.35)); P([7.8],600,0.35); E.append((boom(0.5),10.84,0.6))
        E.append((CH,13.6,0.35)); E.append((pop(600,0.1),16.6,0.4)); E.append((boom(0.6),18.4,0.7))
        E.append((pop(1200,0.08),26.25,0.4)); E.append((BZ,27.85,0.35)); E.append((BZ,29.81,0.4)); E.append((riser(0.5),30.69,0.35)); E.append((boom(0.8),33.61,0.9))
        E.append((pop(700,0.1),35.45,0.4)); P([40.39,42.27],900,0.35,200); E.append((pop(400,0.14),43.23,0.7)); K([43.23+k*0.05 for k in range(12)],0.15)
        E.append((BZ,48.38,0.4)); E.append((boom(0.6),50.3,0.7)); E.append((pop(700,0.1),51.3,0.35))
        E.append((pop(600,0.1),55.9,0.45)); E.append((BZ,57.46,0.35)); E.append((boom(0.8),58.78,0.9))
        E.append((pop(800,0.1),60.35,0.4)); E.append((pop(500,0.1),65.47,0.4)); E.append((BZ,68.87,0.4)); E.append((pop(1100,0.1),70.2,0.4))
        K([71.3+i*0.28 for i in range(5)],0.45); E.append((CH,73.31,0.35))
        E.append((pop(900,0.1),74.55,0.4)); E.append((pop(1200,0.1),75.47,0.45)); E.append((pop(600,0.1),75.75,0.4)); E.append((pop(1000,0.1),76.59,0.35))
        E.append((riser(1.4),80.5,0.5)); E.append((boom(0.8),81.95,0.8)); E.append((pop(1000,0.1),82.55,0.4)); E.append((pop(1200,0.1),84.87,0.45))
    if v=='h2':
        dur,pulse=23.2,(0.5,21.0)
        E.append((BO,0.0,0.9)); E.append((pop(400,0.12),2.92,0.6)); K([0.3+k*0.17 for k in range(16)],0.08)
        W([3.55,6.25,13.9,15.95,18.4],0.45)
        E.append((pop(900,0.1),4.28,0.45)); E.append((BZ,4.96,0.35)); E.append((pop(700,0.1),5.3,0.35))
        E.append((pop(600,0.1),8.0,0.4)); E.append((pop(400,0.14),10.08,0.55)); E.append((riser(0.6),12.12,0.4)); E.append((boom(0.7),13.24,0.85))
        E.append((pop(700,0.1),14.1,0.4)); E.append((CH,14.71,0.45)); E.append((pop(1200,0.1),14.95,0.4))
        E.append((pop(500,0.1),16.23,0.45)); E.append((BZ,17.83,0.45)); E.append((pop(900,0.12),18.6,0.45)); E.append((CH,21.11,0.4))
    if v=='m1':
        dur,pulse=30.4,(0.5,28.0)
        E.append((BO,0.0,0.9)); E.append((riser(1.6),0.4,0.45)); E.append((boom(0.6),5.16,0.7))
        W([6.1,11.5,15.2,20.3,25.4],0.45)
        E.append((pop(400,0.14),8.52,0.5)); E.append((pop(600,0.12),9.32,0.45)); K([11.04+k*0.12 for k in range(4)],0.35)
        E.append((boom(0.7),12.28,0.8)); K([12.88+k*0.08 for k in range(28)],0.12); E.append((riser(0.5),13.52,0.35)); E.append((BZ,14.28,0.4))
        E.append((pop(1200,0.08),17.2,0.35)); E.append((pop(500,0.14),17.36,0.5)); E.append((boom(0.6),18.68,0.7))
        E.append((pop(900,0.1),21.96,0.45)); E.append((boom(0.6),22.96,0.6)); E.append((whoosh(0.3,False),23.56,0.5)); E.append((boom(0.5),24.16,0.6))
        E.append((pop(800,0.1),26.0,0.35)); E.append((CH,28.16,0.45))
    if v=='s2':
        dur,pulse=29.9,(2.0,27.5)
        E.append((BO,0.0,0.9)); E.append((pop(1000,0.08),2.0,0.5)); E.append((CH,2.2,0.35)); E.append((boom(0.7),3.88,0.8))
        W([5.3,9.3,15.3,17.4,23.0],0.45)
        P([5.92,6.68,7.36,8.04],700,0.4,120)
        K([10.6+k*0.28 for k in range(12)],0.35); P([10.6+k*0.28 for k in range(12)],1400,0.12)
        E.append((boom(0.6),13.76,0.6)); E.append((BZ,14.68,0.35))
        E.append((riser(0.9),15.45,0.4)); E.append((boom(0.6),16.84,0.7))
        K([20.84,21.14,21.44],0.45); E.append((pop(900,0.12),23.2,0.45)); E.append((boom(0.5),25.44,0.6)); E.append((CH,27.6,0.45))
    if v=='w1':
        dur,pulse=27.8,(2.0,25.5)
        E.append((BO,0.0,0.9)); E.append((riser(0.8),1.8,0.4)); E.append((boom(0.7),2.64,0.8)); E.append((BZ,4.68,0.3))
        W([5.55,13.7,19.4,23.4],0.45)
        P([8.6,9.36,10.12,10.92,11.64],700,0.4,90); E.append((riser(0.6),12.48,0.35))
        E.append((pop(500,0.12),15.0,0.4)); E.append((boom(0.6),15.2,0.7)); K([17.6+k*0.08 for k in range(12)],0.25); E.append((boom(0.5),18.68,0.6))
        K([19.6+i*0.22 for i in range(9)],0.3); E.append((BZ,22.4,0.45))
        E.append((pop(900,0.12),23.6,0.45)); E.append((pop(1500,0.06),24.84,0.6)); E.append((CH,25.68,0.45))
    if v in('c1','c2','c3'):
        dur,pulse=29.7,(0.2,27.3)
        E.append((BO,0.0,0.8)); K([k*0.25 for k in range(26)],0.12); P([3.2,6.4],1200,0.3)
        E.append((boom(0.6),2.64,0.7)); E.append((BZ,6.16,0.4))
        W([7.0,15.2,19.5,24.3],0.45)
        P([10.08,10.68,11.72],800,0.45,150); E.append((boom(0.7),12.44,0.8)); E.append((BZ,14.48,0.35))
        E.append((boom(0.6),16.44,0.7)); E.append((pop(600,0.1),17.44,0.45)); E.append((pop(800,0.1),18.5,0.35))
        E.append((whoosh(0.5,False),22.68,0.5)); E.append((boom(0.6),23.12,0.7))
        E.append((pop(900,0.12),24.5,0.45)); K([24.68+k*0.33 for k in range(8)],0.35); E.append((CH,27.36,0.45))
    if v=='o1':
        dur,pulse=32.2,(0.2,29.8)
        E.append((BO,0.0,0.8)); E.append((boom(0.6),1.04,0.7)); E.append((boom(0.6),3.16,0.6))
        W([3.1,9.8,21.0,24.7],0.45)
        P([5.0,5.5,6.0],800,0.4,100)
        E.append((pop(700,0.1),13.7,0.45)); E.append((pop(1100,0.05),15.22,0.6)); E.append((boom(0.5),15.22,0.5))
        P([17.0,17.3,17.6,17.9],900,0.45,150); E.append((CH,18.1,0.5))
        E.append((boom(0.6),21.46,0.7)); E.append((whoosh(0.5,False),22.0,0.4)); E.append((BZ,23.0,0.45))
        E.append((pop(900,0.12),24.9,0.45)); K([25.1+k*0.33 for k in range(8)],0.3); E.append((CH,30.4,0.45))
    return dur,pulse,E

v=sys.argv[1]; dur,(p0,p1),E=ev(v)
out=np.zeros(int(SR*dur)); t=np.arange(len(out))/SR
pad=sum(np.sin(2*np.pi*f*t+i) for i,f in enumerate([55,82.4,110,164.8]))*0.018
pad*=0.6+0.4*np.sin(2*np.pi*t/8); out+=pad
for k in np.arange(p0,p1,60/100):
    i=int(k*SR); s=boom(0.25)*0.22; n=min(len(s),len(out)-i); out[i:i+n]+=s[:n]
for s,tt,g in E:
    i=max(0,int(tt*SR)); n=min(len(s),len(out)-i); out[i:i+n]+=s[:n]*g
fade=int(SR*1.0); out[-fade:]*=np.linspace(1,0,fade)
out=np.tanh(out*1.2)*0.8
sf.write(f'work/{v}_sfx.wav',out.astype(np.float32),SR); print(v,'sfx ok',dur)
