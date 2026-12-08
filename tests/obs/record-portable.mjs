// Windows integration test. Requires installed OBS Studio + obs-browser, .NET Framework and WSL Ubuntu/ffmpeg.
// Uses a temporary portable OBS copy. The scene contains only one local overlay.
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { once } from 'node:events';
import { mkdtemp, mkdir, cp, writeFile, rm, readdir, readFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { createInterface } from 'node:readline';
import net from 'node:net';
import { randomBytes, createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../../',import.meta.url));
const temp = await mkdtemp(path.join(tmpdir(),'VoiceDock-portable-record-'));
const portable = path.join(temp,'obs');
const config = path.join(portable,'config','obs-studio');
const recording = path.join(temp,'recording');
const sleep = ms => new Promise(resolve=>setTimeout(resolve,ms));
const hash = x=>createHash('sha256').update(x).digest('base64');
let fixture,obs,socket,sequence=0;
const pending = new Map();

function run(command,args,options={}) {
  const result=spawnSync(command,args,{windowsHide:true,maxBuffer:24*1024*1024,...options});
  if(result.error || result.status!==0) throw Error(command+' failed '+(result.stderr||'').toString().slice(-600));
  return result.stdout;
}
async function connect(port,password) {
  for(let attempt=0;attempt<100;attempt++) {
    try {
      return await new Promise((resolve,reject)=>{
        const ws=new WebSocket('ws://127.0.0.1:'+port);
        const timeout=setTimeout(()=>{ws.close();reject(Error('OBS connection timeout'));},1500);
        const abort=()=>{clearTimeout(timeout);reject(Error('OBS websocket unavailable'));};
        ws.onerror=abort;ws.onclose=abort;
        ws.onmessage=({data})=>{
          const {op,d}=JSON.parse(data);
          if(op===0) {
            assert.ok(d.authentication,'only the password-protected test endpoint is permitted');
            const auth=hash(hash(password+d.authentication.salt)+d.authentication.challenge);
            ws.send(JSON.stringify({op:1,d:{rpcVersion:1,authentication:auth,eventSubscriptions:0}}));
          }
          if(op===2){clearTimeout(timeout);resolve(ws);}
          if(op===7){pending.get(d.requestId)?.(d);pending.delete(d.requestId);}
        };
      });
    } catch { if(obs.exitCode!==null)break; await sleep(300); }
  }
  throw Error('Isolated OBS did not start accepting authenticated requests.');
}
function rpc(requestType,requestData={}) {
  const requestId=String(++sequence);
  return new Promise((resolve,reject)=>{
    const alarm=setTimeout(()=>{pending.delete(requestId);reject(Error('timeout: '+requestType));},7000);
    pending.set(requestId,d=>{clearTimeout(alarm); d.requestStatus.result?resolve(d.responseData||{}):reject(Error(requestType+' code '+d.requestStatus.code));});
    socket.send(JSON.stringify({op:6,d:{requestType,requestId,requestData}}));
  });
}
function probeMovie(movie) {
  const wsl=path.join(process.env.WINDIR,'System32','wsl.exe');
  const tool=(cmd,args)=>run(wsl,['-d','Ubuntu','--exec',cmd,...args]);
  const movieLinux=tool('wslpath',['-u',movie]).toString().trim();
  const info=JSON.parse(tool('ffprobe',['-v','error','-show_streams','-show_format','-of','json',movieLinux]));
  const tracks=info.streams.map(s=>s.codec_type+':'+s.codec_name);
  assert.ok(tracks.includes('video:h264'),tracks.join(','));
  if(info.streams.some(s=>s.codec_type==='audio')){
    const samples=tool('ffmpeg',['-loglevel','error','-i',movieLinux,'-map','0:a:0','-ac','1','-f','f32le','pipe:1']);
    let peak=0;
    for(let i=0;i+4<=samples.length;i+=4)peak=Math.max(peak,Math.abs(samples.readFloatLE(i)));
    assert.ok(peak<0.00001,'overlay-only recording must be silent');
    console.log('OBS audio-track peak:',peak);
  }
  const video=tool('ffmpeg',['-loglevel','error','-i',movieLinux,'-map','0:v:0','-vf','fps=4,scale=320:180','-pix_fmt','rgb24','-f','rawvideo','pipe:1']);
  let red=0,greenBoth=0;
  const frameBytes=320*180*3;
  for(let start=0;start+frameBytes<=video.length;start+=frameBytes){
    let redPixels=0,greenA=0,greenB=0;
    for(let y=2;y<75;y++)for(let x=2;x<220;x++){
      const offset=start+3*(y*320+x);
      const [r,g,b]=video.subarray(offset,offset+3);
      if(r>120&&r>g*1.8&&r>b*2&&x<75)redPixels++;
      if(g>95&&g>r*1.65&&g>b*1.28){if(x<75)greenA++;else greenB++;}
    }
    if(redPixels>60)red++;
    if(greenA>60&&greenB>60)greenBoth++;
  }
  console.log(JSON.stringify({duration:Number(info.format.duration),tracks,redFrames:red,twoGreenFrames:greenBoth}));

  assert.ok(red>=3&&greenBoth>=3,'fixed overlay changed color, layout and speaker states in recorded video');
}

async function testMicrophone(port,password,version) {
  // Loop a generated waveform through isolated OBS inputs. No hardware capture.
  const wav=Buffer.alloc(44+96000);
  wav.write('RIFF'); wav.writeUInt32LE(wav.length-8,4); wav.write('WAVEfmt ',8);
  wav.writeUInt32LE(16,16); wav.writeUInt16LE(1,20); wav.writeUInt16LE(1,22);
  wav.writeUInt32LE(48000,24); wav.writeUInt32LE(96000,28);
  wav.writeUInt16LE(2,32); wav.writeUInt16LE(16,34); wav.write('data',36); wav.writeUInt32LE(96000,40);
  for(let i=0;i<48000;i++) wav.writeInt16LE(Math.round(9000*Math.sin(2*Math.PI*440*i/48000)),44+i*2);
  const tone=path.join(temp,'fixture.wav');
  await writeFile(tone,wav);
  for(const inputName of ['FixtureMic','FixtureCall'])
    await rpc('CreateInput',{sceneName:'Fixture',inputName,inputKind:'ffmpeg_source',
      inputSettings:{local_file:tone,is_local_file:true,looping:true},sceneItemEnabled:true});
  const fader=async inputName=>(await rpc('GetInputVolume',{inputName})).inputVolumeDb;
  const client=spawn(path.join(root,'dist','VoiceDock.Tests.exe'),['--obs-mic-fixture',String(port)],
    {stdio:['pipe','inherit','inherit'],windowsHide:true,env:{...process.env,VOICEDOCK_FIXTURE_PASSWORD:password}});
  const exited=once(client,'exit');
  try {
    await sleep(2200);
    assert.equal(await fader('FixtureMic'),0);
    client.stdin.write('speak\n');
    for(let i=0;i<40 && await fader('FixtureMic')>=0;i++) await sleep(250);
    assert.ok(await fader('FixtureMic')<0,'microphone should attenuate during speech');
    await rpc('SetInputMute',{inputName:'FixtureMic',inputMuted:true});
    await sleep(300);
    const held=await fader('FixtureMic');
    await sleep(2200);
    assert.equal(await fader('FixtureMic'),held,'muted microphone must hold');
    assert.equal(await fader('FixtureCall'),0,'only mic fader may change');
    await rpc('SetInputVolume',{inputName:'FixtureCall',inputVolumeDb:-6});
    await rpc('SetInputVolume',{inputName:'FixtureMic',inputVolumeDb:-20});
    await rpc('SetInputMute',{inputName:'FixtureMic',inputMuted:false});
    // -14.2 dBFS tone, -22 dBFS target and -6 dB reference => about -14 dB mic fader.
    for(let i=0;i<80 && await fader('FixtureMic') < -15.5;i++) await sleep(250);
    const matched=await fader('FixtureMic');
    assert.ok(matched >= -15.5 && matched <= -12,'quiet mic must converge on the reference-adjusted target');
    await sleep(2600);
    assert.ok(Math.abs(await fader('FixtureMic')-matched)<0.1,'balanced mic should hold');
    console.log('PASS: authenticated OBS '+version.obsVersion+' microphone adjustment, speech and mute holds');
  } finally {
    client.stdin.end('quit\n');
    await exited;
  }
}

try {
  assert.equal(process.platform,'win32');
  const installed=path.join(process.env.ProgramFiles,'obs-studio');
  await mkdir(portable);await mkdir(recording);
  for(const folder of ['bin','data','obs-plugins']) await cp(path.join(installed,folder),path.join(portable,folder),{recursive:true});
  const profiles=path.join(config,'basic','profiles','VoiceDockQA');
  const scenes=path.join(config,'basic','scenes');
  await mkdir(profiles,{recursive:true});await mkdir(scenes,{recursive:true});
  await writeFile(path.join(portable,'portable_mode.txt'),'');
  const reservation=net.createServer();reservation.listen(0,'127.0.0.1');await once(reservation,'listening');
  const port=reservation.address().port;await new Promise(r=>reservation.close(r));
  const password=randomBytes(32).toString('hex');
  await writeFile(path.join(config,'global.ini'),'[General]\nFirstRun=false\nLastVersion=486539266\nEnableAutoUpdates=false\n[Basic]\nProfile=VoiceDockQA\nProfileDir=VoiceDockQA\nSceneCollection=VoiceDockQA\nSceneCollectionFile=VoiceDockQA\n[BasicWindow]\nWarnBeforeStoppingRecord=false\nSysTrayEnabled=true\n[OBSWebSocket]\nFirstLoad=false\nServerEnabled=true\nAuthRequired=true\nAlertsEnabled=false\nServerPort='+port+'\nServerPassword='+password+'\n');
  await writeFile(path.join(profiles,'basic.ini'),'[General]\nName=VoiceDockQA\n[Output]\nMode=Simple\n[SimpleOutput]\nFilePath='+recording.replaceAll('\\','/')+'\nRecFormat=mkv\nRecQuality=Small\nRecEncoder=x264\n[Video]\nBaseCX=320\nBaseCY=180\nOutputCX=320\nOutputCY=180\nFPSCommon=30\n[Audio]\nSampleRate=48000\nChannelSetup=Stereo\n');
  await writeFile(path.join(scenes,'VoiceDockQA.json'),JSON.stringify({name:'VoiceDockQA',current_scene:'Fixture',current_program_scene:'Fixture',scene_order:[{name:'Fixture'}],sources:[{name:'Fixture',id:'scene',versioned_id:'scene',settings:{items:[]}}]}));
  const executable=path.join(temp,'RecordFixture.exe');
  run(path.join(process.env.WINDIR,'Microsoft.NET','Framework64','v4.0.30319','csc.exe'),
    ['/nologo','/target:exe','/out:'+executable,path.join(root,'app','Obs.cs'),path.join(root,'tests','obs','RecordFixture.cs'),
     ...['source.js','source.html'].map(n=>'/resource:'+path.join(root,'app','web',n)+',VoiceDock.'+n)]);
  fixture=spawn(executable,[path.join(temp,'fixture')],{stdio:['pipe','pipe','inherit'],windowsHide:true});
  const [base]=await once(createInterface({input:fixture.stdout}),'line');
  assert.equal((await fetch(base+'/audio/42')).status,404);
  const bin=path.join(portable,'bin','64bit');
  obs=spawn(path.join(bin,'obs64.exe'),['--portable','--multi','--minimize-to-tray','--disable-updater','--profile','VoiceDockQA','--collection','VoiceDockQA'],
    {cwd:bin,stdio:'ignore',windowsHide:true});
  socket=await connect(port,password);
  const version=await rpc('GetVersion');
  assert.equal((await rpc('GetProfileList')).currentProfileName,'VoiceDockQA');
  assert.equal((await rpc('GetSceneCollectionList')).currentSceneCollectionName,'VoiceDockQA');
  assert.equal((await rpc('GetSceneList')).currentProgramSceneName,'Fixture');
  assert.equal((await rpc('GetInputList')).inputs.length,0,'no mic or desktop input');
  if(process.argv.includes('--mic')) {
    await testMicrophone(port,password,version);
  } else {
    for(const [inputName,route] of [['FixtureOverlay','overlay']]){
      await rpc('CreateInput',{sceneName:'Fixture',inputName,inputKind:'browser_source',inputSettings:{
        url:base+'/'+route,width:320,height:180,shutdown:false,css:'body{background-color:rgba(0,0,0,0);margin:0;overflow:hidden;}'},sceneItemEnabled:true});
    }
    console.log('Portable OBS '+version.obsVersion+'; only the fixed overlay is present.');
    await sleep(2800);await rpc('StartRecord');await sleep(9200);
    const report=await rpc('StopRecord');
    const movie=path.resolve(report.outputPath);
    assert.equal(path.dirname(movie).toLowerCase(),path.resolve(recording).toLowerCase());
    let verified=false;
    for(let attempt=0;attempt<6&&!verified;attempt++){
      await sleep(400);try{probeMovie(movie);verified=true;}catch(error){if(attempt===5)throw error;}
    }
  }
} catch (e) {
  // Technical diagnostics from our copy only. Do not emit OBS source URLs or keys.
  try {const logs=path.join(config,'logs');const last=(await readdir(logs)).sort().pop();
    const log=await readFile(path.join(logs,last),'utf8');
    console.error(log.split(/\r?\n/).filter(x=>/Portable mode|obs-browser:|Failed to|error:|WebSocket server|recording stopped/i.test(x)&&!/http|password|key/i.test(x)).slice(-14).join('\n'));
  } catch {}
  throw e;
} finally {
  socket?.close();
  if(obs && obs.exitCode===null){
    // Only stop the isolated child we created, after recording has been finalized.
    const quit=once(obs,'exit');obs.kill();await Promise.race([quit,sleep(3000)]);
  }
  if(fixture && fixture.exitCode===null){const quit=once(fixture,'exit');fixture.stdin.end('\n');await Promise.race([quit,sleep(3000)]);}
  assert.equal(path.dirname(path.resolve(temp)),path.resolve(tmpdir()));
  assert.ok(path.basename(temp).startsWith('VoiceDock-portable-record-'));
  await rm(temp,{recursive:true,force:true,maxRetries:8,retryDelay:350});
}
