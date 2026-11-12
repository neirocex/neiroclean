const {chromium}=require('playwright');
(async()=>{const b=await chromium.launch();
for(const [f,w,h] of [['botava',640,640],['botdesc',640,360]]){
 const p=await b.newPage({viewport:{width:w,height:h},deviceScaleFactor:f=='botdesc'?2:1});
 await p.goto('file://'+process.cwd()+'/'+f+'.html');await p.waitForTimeout(400);
 await p.screenshot({path:f+'.png'});}
await b.close();})();
