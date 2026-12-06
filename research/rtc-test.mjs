// Node 22+, no npm dependencies. Uses only the locally served fixture and a fresh browser profile.
import {spawn} from 'node:child_process';
import {createServer} from 'node:http';
import {mkdtemp,readFile,rm} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {once} from 'node:events';
const html = await readFile(new URL('rtc.html', import.meta.url));
const measurement = await readFile(new URL('measure.js',import.meta.url),'utf8');
const server = createServer((req,res)=>{ res.setHeader('Content-Type','text/html');res.end(html); });
server.listen(0,'127.0.0.1');
await once(server,'listening');
const profile=await mkdtemp(join(tmpdir(),'voicedock-rtc-'));
const chrome=spawn(process.env.CHROME_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe',
  ['--headless=new','--remote-debugging-pipe','--no-first-run','--disable-background-networking',
   '--autoplay-policy=no-user-gesture-required','--user-data-dir='+profile,'about:blank'],
  {stdio:['ignore','ignore','ignore','pipe','pipe'],windowsHide:true});
const exited=once(chrome,'exit');
let id=0,buffer='';
const pending=new Map();
chrome.stdio[4].setEncoding('utf8').on('data',chunk=>{
  buffer+=chunk;
  let end;
  while((end=buffer.indexOf('\0'))>=0){
    const msg=JSON.parse(buffer.slice(0,end));buffer=buffer.slice(end+1);
    const done=pending.get(msg.id);
    if(done){pending.delete(msg.id);done(msg);}
  }
});
function command(method,params={},sessionId){
  return new Promise((resolve,reject)=>{
    const key=++id;
    const timeout=setTimeout(()=>{pending.delete(key);reject(Error(method+' timeout'));},22000);
    pending.set(key,msg=>{clearTimeout(timeout);msg.error?reject(Error(msg.error.message)):resolve(msg.result);});
    chrome.stdio[3].write(JSON.stringify({id:key,method,params,sessionId})+'\0');
  });
}
try {
  const {targetId}=await command('Target.createTarget',{url:'about:blank'});
  const {sessionId}=await command('Target.attachToTarget',{targetId,flatten:true});
  const call=(method,params)=>command(method,params,sessionId);
  const evaluate=async(expression,contextId)=>{
    const r=await call('Runtime.evaluate',{expression,contextId,awaitPromise:true,returnByValue:true});
    if(r.exceptionDetails)throw Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text);
    return r.result.value;
  };
  const {frameId}=await call('Page.navigate',{url:'http://127.0.0.1:'+server.address().port});
  let count;
  for(let i=0;i<50 && !count;i++){
    await new Promise(r=>setTimeout(r,100));
    count=await evaluate('window.fixture');
  }
  if(count!==2)throw Error('Two receivers required');
  const {executionContextId}=await call('Page.createIsolatedWorld',{frameId,worldName:'voicedock-fixture'});
  const countScript = await readFile(new URL('visibility-extension/count-tracks.js', import.meta.url),'utf8');
  const visible = await evaluate(countScript, executionContextId);
  if (visible.uniqueLiveAudioTracks !== 2) throw Error('Expected two DOM tracks');
  const domSources = "[...document.querySelectorAll('audio')].map(el=>({id:el.dataset.fixtureId,stream:el.srcObject}))";
  const result = await evaluate(measurement + '(' + domSources + ')',executionContextId);
  await evaluate("document.querySelectorAll('audio').forEach(el=>el.remove())");
  const detached = await evaluate(countScript, executionContextId);
  if (detached.mediaElements !== 0 || detached.uniqueLiveAudioTracks !== 0) throw Error('Expected empty DOM');
  const owned = await evaluate(measurement + '(window.fixtureReceivers())');
  console.log(JSON.stringify({visible,detached,owned},null,2));
  if (!owned.pass) process.exitCode=1;
  console.log(JSON.stringify({receivers:count,...result},null,2));
  if(!result.pass)process.exitCode=1;
} finally {
  chrome.kill();await exited;server.closeAllConnections();server.close();
  await rm(profile,{recursive:true,force:true,maxRetries:5,retryDelay:300});
}
