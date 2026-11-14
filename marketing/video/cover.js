// node cover.js out.png t  — кадр-обложка: сцена в момент t, без субтитров и счётчика, карточка-противоречие поверх
const {chromium}=require('playwright');const [,,out,t]=process.argv;
(async()=>{const b=await chromium.launch();const p=await b.newPage({viewport:{width:1080,height:1920}});
await p.goto('file://'+process.cwd()+'/scene_built.html');await p.waitForTimeout(500);
await p.evaluate(t=>{frame(t);
  document.getElementById('subs').style.display='none';
  const h=document.getElementById('hud'); if(h) h.style.visibility='hidden';
  const k=document.getElementById('hook'); if(k){ k.style.visibility='visible'; k.style.opacity=1; k.style.transform='none'; }
  ['fl','fin'].forEach(id=>{const e=document.getElementById(id); if(e) e.style.visibility='hidden';});
  document.querySelectorAll('.stamp,.tagp').forEach(e=>e.style.visibility='hidden');
},+t);
await p.screenshot({path:out});await b.close();})();
