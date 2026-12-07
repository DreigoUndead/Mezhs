const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { spawn } = require('node:child_process');
const readline = require('node:readline');
const root = path.resolve(__dirname, '..');
const fixtures = path.join(__dirname, 'fixtures', 'image-dimensions');
const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'mezhs-image-test-'));
const executable = process.env.MEZHS_TEST_ELECTRON || require(path.join(root, 'electron', 'node_modules', 'electron'));
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
const modulePath = path.join(temp, 'provider.cjs');
fs.writeFileSync(modulePath, `const { app, BrowserWindow } = require('electron');
const fs = require('node:fs');
module.exports = {
 name:'Metadata Test', homeUrl:'data:text/html,provider',
 operations: {
  async inspect({window}) {
   const helper = BrowserWindow.getAllWindows().find(w => w.webContents.getURL().startsWith('mezhs-image:'));
   const pid = helper?.webContents.getOSProcessId();
   const metrics = app.getAppMetrics();
   return { providerId:window.id, helperId:helper?.id, sandbox:metrics.find(m=>m.pid===pid)?.sandboxed,
    linuxStatus:process.platform==='linux' && pid ? fs.readFileSync('/proc/'+pid+'/status','utf8').split(String.fromCharCode(10)).filter(s=>/^(Seccomp|NoNewPrivs):/.test(s)):null,
    noSandbox:app.commandLine.hasSwitch('no-sandbox'), count:BrowserWindow.getAllWindows().length,
    rssKiB:metrics.reduce((sum,m)=>sum+m.memory.workingSetSize,0) };
  },
  async crash() { BrowserWindow.getAllWindows().find(w=>w.webContents.getURL().startsWith('mezhs-image:')).webContents.forcefullyCrashRenderer(); return true; },
  async probe({args}) {
   const w=BrowserWindow.getAllWindows().find(w=>w.webContents.getURL().startsWith('mezhs-image:'));
   return w.webContents.executeJavaScript('new Promise(resolve=>{const i=new Image();i.onload=()=>resolve(true);i.onerror=()=>resolve(false);i.src='+JSON.stringify(args.url)+';})');
  },
  async popup({window}) {
   const popup = await new Promise((resolve,reject)=>{
    const timer=setTimeout(()=>reject(new Error('Popup timeout')),3000);
    window.webContents.once('did-create-window',w=>{clearTimeout(timer);resolve(w);});
    window.webContents.executeJavaScript("window.open('about:blank'); undefined").catch(reject);
   });
   try { return { sandbox:popup.webContents.getLastWebPreferences().sandbox, sameSession:popup.webContents.session===window.webContents.session }; }
   finally { popup.destroy(); }
  },
  async hold({window}) { await new Promise(r=>setTimeout(r,1500)); return window.id; },
  async stopGeneration() { throw new Error('Unexpected provider stop'); }
 }, async isAuthorized(){return true;}
};`);
const child=spawn(executable,[root+'/electron','--user-data-dir='+path.join(temp,'userdata')],{env:{...process.env, MEZHS_GUEST:'0',MEZHS_PROFILE_DIRECTORY:path.join(temp,'profile'),MEZHS_BROWSER_MODULE:modulePath,MEZHS_SHOW_BROWSER:'0',MEZHS_REQUIRE_AUTHORIZATION:'0',MEZHS_PARENT_PROCESS_ID:String(process.pid)},stdio:['ignore','pipe','pipe']});
let stderr=''; child.stderr.on('data',v=>stderr+=v);
let port;
async function request(route,body) {
 const r=await fetch('http://127.0.0.1:'+port+route,body===undefined?{}:{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)});
 return {http:r.status,...await r.json()};
}
async function invoke(operation,args={},contextId='test') {
 const response=await request('/invoke',{operation,arguments:args,contextId});
 assert.equal(response.http,202); return response.operationId;
}
async function result(id) {
 for(let i=0;i<600;i++) { const r=await request('/invoke/'+id); if(!['queued','running'].includes(r.status)) return r; await sleep(20); }
 throw new Error('Operation timeout');
}
async function call(operation,args,contextId) { const r=await result(await invoke(operation,args,contextId)); assert.equal(r.status,'completed',JSON.stringify(r)); return r.result; }
const image=(name,type)=>({localPath:path.join(fixtures,name),contentType:'image/'+type});
(async()=>{
 try {
  port=await new Promise((resolve,reject)=>{const timeout=setTimeout(()=>reject(new Error('Host startup timeout')),15000);child.once('exit',code=>{clearTimeout(timeout);reject(new Error('Host exited '+code));});child.once('error',reject);readline.createInterface({input:child.stdout}).on('line',line=>{try{const m=JSON.parse(line);if(m.event==='ready'){clearTimeout(timeout);resolve(m.port);}else if(m.event==='error'){clearTimeout(timeout);reject(new Error(m.error));}}catch{}});});
  const baseline=await call('inspect');
  assert.deepEqual(await call('popup'),{sandbox:false,sameSession:true});
  for(const [name,type,w,h] of [['sample.png','png',2,3],['sample.gif','gif',2,3],['sample.jpg','jpeg',2,3],['progressive.jpg','jpeg',2,3],['large-metadata.jpg','jpeg',2,3],['lossy.webp','webp',2,3],['lossless.webp','webp',2,3],['alpha.webp','webp',2,3],['sample.bmp','bmp',2,3],['oriented.jpg','jpeg',3,2]]) {
   assert.deepEqual(await call('imageDimensions',image(name,type)),{width:w,height:h},name);
  }
  const inspected=await call('inspect'); console.log('Sandbox and memory',JSON.stringify(inspected));
  assert.equal(inspected.noSandbox,false);assert.equal(inspected.providerId,baseline.providerId);assert.equal(inspected.count,baseline.count+1);
  if(process.platform==='win32')assert.equal(inspected.sandbox,true);
  if(process.platform==='linux')assert.ok(inspected.linuxStatus.some(s=>/^Seccomp:\\s+2$/.test(s)));
  assert.equal(await call('probe',{url:'file:///etc/passwd'}),false);
  assert.equal(await call('probe',{url:'http://127.0.0.1:'+port+'/unexpected'}),false);
  const invalid=await result(await invoke('imageDimensions',{localPath:path.join(temp,'missing-private-name'),contentType:'image/png'}));
  assert.equal(invalid.status,'failed'); assert.ok(!JSON.stringify(invalid).includes('missing-private-name'));
  await call('imageDimensions',image('sample.png','png'));
  await call('crash'); await sleep(250);
  assert.deepEqual(await call('imageDimensions',image('sample.png','png')),{width:2,height:3});
  const slow=path.join(temp,'limit.jpg');const jpeg=fs.readFileSync(path.join(fixtures,'sample.jpg'));const seg=Buffer.alloc(65537);Buffer.from('ffe2ffff','hex').copy(seg);fs.writeFileSync(slow,Buffer.concat([jpeg.subarray(0,2),...Array(35).fill(seg),jpeg.subarray(2)]));
  const args={localPath:slow,contentType:'image/jpeg'};
  const active=await invoke('imageDimensions',args); const queued=await invoke('imageDimensions',args); const provider=await invoke('hold');
  assert.equal((await request('/invoke/'+active+'/stop',{})).outcome,'notActive');
  assert.equal((await request('/invoke/'+queued+'/cancel',{})).cancelled,true);
  assert.equal((await request('/invoke/'+active+'/cancel',{})).cancelled,true);
  assert.equal((await result(provider)).result,baseline.providerId);
  assert.deepEqual(await call('imageDimensions',image('sample.png','png')),{width:2,height:3});
  const capped=await result(await invoke('imageDimensions',args)); assert.equal(capped.code,'image_metadata_input_limit',JSON.stringify(capped));
  assert.deepEqual(await Promise.all(Array.from({length:8},()=>call('imageDimensions',image('sample.png','png')))),Array.from({length:8},()=>({width:2,height:3})));
  // Sample the complete Electron process tree during bounded synthetic workloads.
  const zlib = require('node:zlib');
  function chunk(type, data) {
   const body = Buffer.concat([Buffer.from(type), data]);
   let crc = 0xffffffff;
   for (const byte of body) { crc ^= byte; for (let bit = 0; bit < 8; bit++) crc = (crc >>> 1) ^ ((crc & 1) ? 0xedb88320 : 0); }
   const header = Buffer.alloc(4), tail = Buffer.alloc(4);
   header.writeUInt32BE(data.length); tail.writeUInt32BE((crc ^ 0xffffffff) >>> 0);
   return Buffer.concat([header, body, tail]);
  }
  function makePng(size) {
   const header = Buffer.alloc(13); header.writeUInt32BE(size); header.writeUInt32BE(size, 4); header[8]=8;
   const raw = Buffer.alloc((size+1)*size);
   return Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),chunk('IHDR',header),chunk('IDAT',zlib.deflateSync(raw)),chunk('IEND',Buffer.alloc(0))]);
  }
  const large = path.join(temp,'large.png'); fs.writeFileSync(large,makePng(8192));
  const largeArgs = {localPath:large,contentType:'image/png'};
  const before = await call('inspect'); let peak = before.rssKiB;
  for(let n=0;n<5;n++) {
   const id=await invoke('imageDimensions',largeArgs);
   for(;;) {
    peak=Math.max(peak,(await call('inspect')).rssKiB);
    const r=await request('/invoke/'+id);
    if(r.status==='completed'){assert.deepEqual(r.result,{width:8192,height:8192});break;}
    assert.ok(['queued','running'].includes(r.status),JSON.stringify(r));
   }
  }
  await sleep(1000);
  console.log('High-pixel workload (67,108,864 pixels)',JSON.stringify({inputBytes:fs.statSync(large).size,beforeKiB:before.rssKiB,sampledPeakKiB:peak,retainedKiB:(await call('inspect')).rssKiB}));
  const malformed=path.join(temp,'invalid.png');fs.writeFileSync(malformed,Buffer.from('not an image'));
  assert.equal((await result(await invoke('imageDimensions',{localPath:malformed,contentType:'image/png'}))).code,'image_metadata_invalid');
  const oversized=path.join(temp,'oversized.png'); fs.closeSync(fs.openSync(oversized,'w')); fs.truncateSync(oversized,100*1024*1024+1);
  assert.equal((await result(await invoke('imageDimensions',{localPath:oversized,contentType:'image/png'}))).code,'image_metadata_invalid');
  console.log('Final process metrics',JSON.stringify(await call('inspect')));
  console.log('PASS: Electron image metadata host contracts');
 } finally { if(port)await request('/shutdown',{}).catch(()=>{}); await sleep(1000); if(child.exitCode===null)child.kill(); fs.rmSync(temp,{recursive:true,force:true,maxRetries:5,retryDelay:200}); }
})().catch(error=>{console.error(error);console.error(stderr);process.exitCode=1;});
