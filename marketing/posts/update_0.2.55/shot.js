const {chromium}=require('playwright');
(async()=>{const b=await chromium.launch();
 const p=await b.newPage({viewport:{width:1600,height:900},deviceScaleFactor:1});
 await p.goto('file://'+process.cwd()+'/cover_main.html');await p.waitForTimeout(500);
 await p.screenshot({path:'main_pack/cover.png'});
 // картинка для канала программы 1280×720
 const q=await b.newPage({viewport:{width:1280,height:720},deviceScaleFactor:1});
 await q.goto('file://'+process.cwd()+'/post_prog.html');await q.waitForTimeout(500);
 await q.screenshot({path:'program_channel/post.png'});
 await b.close();})();
