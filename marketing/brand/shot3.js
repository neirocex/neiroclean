const {chromium}=require('playwright');
(async()=>{const b=await chromium.launch();
for(const f of ['p_install','p_release','p_promo']){
 const p=await b.newPage({viewport:{width:1280,height:720},deviceScaleFactor:1});
 await p.goto('file://'+process.cwd()+'/'+f+'.html');await p.waitForTimeout(400);
 await p.screenshot({path:f+'.png'});}
await b.close();})();
