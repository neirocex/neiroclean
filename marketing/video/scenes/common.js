const $ = id => document.getElementById(id);
const cl = (x,a=0,b=1)=>Math.min(b,Math.max(a,x));
const lin = (t,a,b)=>cl((t-a)/(b-a));
const eo = x=>1-Math.pow(1-x,3);
const eb = x=>{const c1=1.70158,c3=c1+1;return 1+c3*Math.pow(x-1,3)+c1*Math.pow(x-1,2)};
const ru = (x,d=1)=>x.toFixed(d).replace('.',',');
function show(el,t,a,b,{fade=.25,dy=60,scale=0}={}){ // появление в a, исчезновение в b
  const i=eo(lin(t,a,a+fade)), o=1-lin(t,b-fade,b);
  const v=Math.min(i,o);
  el.style.opacity=v;
  const s = scale? (0.92+0.08*eb(lin(t,a,a+fade*1.4))) : 1;
  el.style.transform=`translateY(${(1-i)*dy}px) scale(${s})`;
  el.style.visibility = v<=0.001?'hidden':'visible';
  return v;
}
function pop(el,t,a,{from=.6,dx=0,dy=0}={}){ // пружинистое появление
  const v=eb(lin(t,a,a+0.35));
  el.style.opacity=cl(v); el.style.visibility=v<=0.001?'hidden':'visible';
  el.style.transform=`translate(${(1-v)*dx}px,${(1-v)*dy}px) scale(${from+(1-from)*v})`;
  return v;
}
function shake(el,t,a,b,amp=12){ el.style.marginLeft = (t>a&&t<b)? (Math.sin(t*90)*amp*(1-lin(t,a,b)))+'px':'0'; }
// субтитры: группы по 3 слова или до знака препинания
const GROUPS=(()=>{const g=[];let cur=[];WORDS.forEach((w,i)=>{cur.push(w);const nx=WORDS[i+1];const unit=nx&&/^ГБ/.test(nx.w);if((cur.length>=3&&!unit)||/[.?,:»—!]$/.test(w.w)){g.push(cur);cur=[];}});if(cur.length)g.push(cur);return g;})();
function subs(t){
  let gi=-1; GROUPS.forEach((g,i)=>{ if(t>=g[0].s-0.05) gi=i; });
  const S=$('subs');
  if(gi<0){S.innerHTML='';return;}
  const g=GROUPS[gi], last=g[g.length-1], next=GROUPS[gi+1];
  const visible = t < (next? next[0].s-0.05 : last.e+0.6) && t < last.e+0.9;
  S.innerHTML = visible? g.map(w=>`<span class="w ${t>=w.s-0.03?'on':''}" style="transform:scale(${t>=w.s-0.03 && t<w.s+0.12?1.08:1})">${w.w.replace(/[«»]/g,'').replace(/[.,:?!—]+$/,'')}</span>`).join(' '):'';
}
// финал: логотип, «БЕСПЛАТНО» в tf, ссылка в tl
function outro(t,a,tf,tl){
  show($('outro'),t,a,999,{dy:60,scale:1});
  const f=eb(lin(t,tf,tf+0.35)); $('ofree').style.transform=`scale(${0.6+0.4*f})`; $('ofree').style.opacity=cl(f);
  $('olink').style.opacity=eo(lin(t,tl,tl+0.35));
}
const OUTRO_HTML='<div id="outro" class="abs outro"><div class="logo">NEIRO<i>//</i>CLEAN</div><div class="free" id="ofree">БЕСПЛАТНО</div><div class="link" id="olink">ссылка — <b>в профиле</b></div></div>';
