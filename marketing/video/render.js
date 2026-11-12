// node render.js test 0.8,2.5,...   — тестовые кадры test_<t>.jpg
// node render.js frames 30 0 1086   — кадры [from,to) в frames/
const {chromium}=require('playwright');
const [,,mode,a1,from,to]=process.argv;
(async()=>{const b=await chromium.launch();
const p=await b.newPage({viewport:{width:1080,height:1920},deviceScaleFactor:1});
await p.goto('file://'+process.cwd()+'/scene_built.html');await p.waitForTimeout(500);
if(mode==='test'){ for(const t of a1.split(',').map(Number)){ await p.evaluate(t=>frame(t),t); await p.screenshot({path:`test_${t}.jpg`,type:'jpeg',quality:80}); } }
else { const F=+a1; for(let i=+from;i<+to;i++){ await p.evaluate(t=>frame(t),i/F); await p.screenshot({path:`frames/f${String(i).padStart(5,'0')}.jpg`,type:'jpeg',quality:92}); } }
await b.close();})();
