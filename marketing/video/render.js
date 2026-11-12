const {chromium}=require('playwright');
const [,,mode,fps,from,to]=process.argv;
(async()=>{const b=await chromium.launch();
const p=await b.newPage({viewport:{width:1080,height:1920},deviceScaleFactor:1});
await p.goto('file://'+process.cwd()+'/scene_built.html');await p.waitForTimeout(500);
if(mode==='test'){ for(const t of [0.8,2.5,4.5,8,11.5,15,18.9,20.5,24.5,27.9,29.0,30.5,34]){ await p.evaluate(t=>frame(t),t); await p.screenshot({path:`test_${t}.jpg`,type:'jpeg',quality:80}); } }
else { const F=+fps; for(let i=+from;i<+to;i++){ await p.evaluate(t=>frame(t),i/F); await p.screenshot({path:`frames/f${String(i).padStart(5,'0')}.jpg`,type:'jpeg',quality:92}); } }
await b.close();})();
