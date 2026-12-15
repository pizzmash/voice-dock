// Run on Windows: node tests/obs/test.mjs (Chrome and .NET Framework 4.x).
import assert from 'node:assert/strict';
import {spawn,spawnSync} from 'node:child_process';
import {once} from 'node:events';
import {get} from 'node:http';
import {mkdtemp,rm} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {createInterface} from 'node:readline';
import {fileURLToPath} from 'node:url';

const root=fileURLToPath(new URL('../../',import.meta.url));
const temp=await mkdtemp(join(tmpdir(),'voicedock-obs-'));
const executable=join(temp,'obs-fixture.exe');

const csc=join(process.env.WINDIR,'Microsoft.NET','Framework64','v4.0.30319','csc.exe');
const sleep=ms=>new Promise(resolve=>setTimeout(resolve,ms));
let fixture,chrome,fixtureExit,chromeExit;
function request(url,headers={}) {
  return new Promise((resolve,reject)=>{
    get(url,{headers},res=>{res.resume();resolve(res.statusCode);}).on('error',reject);
  });
}
try {
  const compile=spawnSync(csc,['/nologo','/target:exe','/out:'+executable,join(root,'app','Obs.cs'),join(root,'tests','obs','Fixture.cs'),
    ...['source.js','source.html'].map(n=>'/resource:'+join(root,'app','web',n)+',VoiceDock.'+n)],
    {cwd:root,encoding:'utf8',windowsHide:true});
  assert.equal(compile.status,0,compile.error?.message || compile.stdout+compile.stderr);
  const startup=spawnSync(executable,[join(temp,'startup'),'--startup'],{encoding:'utf8',windowsHide:true});
  assert.equal(startup.status,0,startup.stderr+startup.stdout);
  console.log(startup.stdout.trim());
  fixture=spawn(executable,[temp],{stdio:['pipe','pipe','inherit'],windowsHide:true});
  fixtureExit=once(fixture,'exit');
  const [base]=await once(createInterface({input:fixture.stdout}),'line');
  const origin=new URL(base).origin;
  assert.equal(await request(base+'/overlay'),200);
  assert.equal(await request(origin+'/overlay'),404);
  assert.equal(await request(base+'/overlay',{Origin:'https://example.invalid'}),404);
  assert.equal(await request(base+'/overlay',{Host:'example.invalid'}),404);
  assert.equal(await request(base+'/ws/mix'),404);
  assert.equal(await request(base+'/overlay',{ 'Sec-Fetch-Site':'cross-site'}),404);
  console.log('OK: loopback source, token, host, origin, fetch metadata and upgrade checks');

  chrome=spawn(process.env.CHROME_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    ['--headless=new','--remote-debugging-pipe','--disable-background-networking','--no-first-run',
     '--user-data-dir='+join(temp,'profile'),'about:blank'],
    {stdio:['ignore','ignore','ignore','pipe','pipe'],windowsHide:true});
  chromeExit=once(chrome,'exit');
  let counter=0,buffer='';
  const pending=new Map();
  chrome.stdio[4].setEncoding('utf8').on('data',chunk=>{
    buffer+=chunk;
    let end;
    while((end=buffer.indexOf('\0'))>=0){
      const message=JSON.parse(buffer.slice(0,end));buffer=buffer.slice(end+1);
      const callback=pending.get(message.id);
      if(callback){pending.delete(message.id);callback(message);}
    }
  });
  function command(method,params={},sessionId){
    return new Promise((resolve,reject)=>{
      const id=++counter;
      const alarm=setTimeout(()=>{pending.delete(id);reject(Error(method+' timed out'));},12000);
      pending.set(id,r=>{clearTimeout(alarm);r.error?reject(Error(r.error.message)):resolve(r.result);});
      chrome.stdio[3].write(JSON.stringify({id,method,params,sessionId})+'\0');
    });
  }
  async function page(url){
    const {targetId}=await command('Target.createTarget',{url:'about:blank'});
    const {sessionId}=await command('Target.attachToTarget',{targetId,flatten:true});
    await command('Page.navigate',{url},sessionId);
    const evaluate=async expression=>{
      const r=await command('Runtime.evaluate',{expression,awaitPromise:true,returnByValue:true},sessionId);
      if(r.exceptionDetails)throw Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text);
      return r.result.value;
    };
    return evaluate;
  }
  async function until(evaluate,expression) {
    for(let i=0;i<80;i++){if(await evaluate(expression))return;await sleep(80);}
    throw Error('Not ready: '+expression);
  }
  const overlay=await page(base+'/overlay?layout=row&order=b,%20a&size=80');
  await until(overlay,"document.querySelectorAll('.voice-user').length === 2");
  assert.deepEqual(await overlay("[...document.querySelectorAll('.voice-user')].map(n=>[n.dataset.userId,n.classList.contains('speaking')])"),
    [['b',false],['a',true]]);
  assert.equal(await overlay("document.querySelector('#roster').style.flexDirection"),'row');
  assert.equal(await overlay("getComputedStyle(document.querySelector('.voice-avatar')).width"),'80px');
  assert.ok(await overlay("document.querySelector('[data-user-id=a] .voice-avatar').style.backgroundImage.includes('data:image/png;base64,')"));
  assert.equal(await overlay("document.querySelector('[data-user-id=b] .voice-avatar').style.backgroundImage"),'none');
  // A non-repeating image must cover the transparent 3px border of a silent avatar.
  assert.equal(await overlay("getComputedStyle(document.querySelector('[data-user-id=b] .voice-avatar')).backgroundOrigin"),'border-box');
  const custom=await page(base+'/overlay?hide=x,%20b&hideSilent=1&names=0&font=31&gap=21&color=%23ff00aa&opacity=0.3&animation=none');
  await until(custom,"document.querySelectorAll('.voice-user').length===1");
  assert.deepEqual(await custom("(()=>{const el=document.querySelector('.voice-user');const css=getComputedStyle(el);return [el.dataset.userId,el.querySelector('.voice-name').hidden,getComputedStyle(el.querySelector('.voice-name')).fontSize,getComputedStyle(el.querySelector('.voice-avatar')).borderTopColor,getComputedStyle(document.querySelector('#roster')).gap,css.getPropertyValue('--quiet').trim(),document.querySelector('#roster').classList.contains('pulse')];})()"),
    ['a',true,'31px','rgb(255, 0, 170)','21px','0.3',false]);
  const fixed=await page(base+'/overlay');
  await until(fixed,"document.querySelectorAll('.voice-user').length===2");
  fixture.stdin.write('style layout=row&size=77\n');
  await until(fixed,"getComputedStyle(document.querySelector('.voice-avatar')).width==='77px'");
  await fixed("window.oldSocket=socket; socket.close();true");
  await until(fixed,"socket!==window.oldSocket && socket.readyState===1 && document.querySelectorAll('.voice-user').length===2");
  fixture.stdin.write('leave\n');await until(fixed,"document.querySelectorAll('.voice-user').length===0");
  fixture.stdin.write('join\n');await until(fixed,"document.querySelectorAll('.voice-user').length===2");
  for(const path of ['/audio','/audio/a','/ws/mix','/ws/user/a','/worklet.js'])assert.equal(await request(base+path),404);
  console.log('PASS: overlay appearance, roster, settings on fixed URL, reconnect with latest state, retired endpoints unavailable');
} finally {
  if(chrome && chrome.exitCode===null){chrome.kill();await chromeExit;}
  if(fixture && fixture.exitCode===null){fixture.stdin.end('\n');await fixtureExit;}
  await rm(temp,{recursive:true,force:true,maxRetries:5,retryDelay:300});
}
