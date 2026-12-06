const {chromium}=require('playwright');
(async()=>{const b=await chromium.launch();const p=await b.newPage({viewport:{width:256,height:256}});
await p.goto('file://'+process.argv[2]);await p.waitForTimeout(200);
await p.locator('#s').screenshot({path:process.argv[3],omitBackground:true});await b.close();})();
