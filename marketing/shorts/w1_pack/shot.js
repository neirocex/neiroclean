const {chromium}=require('playwright');(async()=>{const b=await chromium.launch();const p=await b.newPage({viewport:{width:1600,height:900}});
await p.goto('file://'+process.cwd()+'/cover.html');await p.waitForTimeout(400);await p.screenshot({path:'cover.png'});await b.close();})();
