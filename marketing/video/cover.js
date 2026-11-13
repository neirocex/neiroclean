// node cover.js out.png t  — кадр-обложка без субтитров
const {chromium}=require('playwright');const [,,out,t]=process.argv;
(async()=>{const b=await chromium.launch();const p=await b.newPage({viewport:{width:1080,height:1920}});
await p.goto('file://'+process.cwd()+'/scene_built.html');await p.waitForTimeout(500);
await p.evaluate(t=>{frame(t);document.getElementById('subs').style.display='none';const h=document.getElementById('hud');if(h)h.style.visibility='hidden';},+t);
await p.screenshot({path:out});await b.close();})();
