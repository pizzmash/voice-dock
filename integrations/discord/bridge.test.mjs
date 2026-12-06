import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { authorize, voiceDockId, defaultRedirect } from './auth.mjs';
import { EventEmitter } from 'node:events';
import { setTimeout as delay } from 'node:timers/promises';
import { metadataPacket, publishMetadata } from './metadata.mjs';
import { probePeerMute } from './mute.mjs';

test('token exchange binds the PKCE challenge, configured redirect, app and granted scopes',async()=>{
  let challenge, authenticated=false;
  const scopes=['rpc','rpc.voice.read'];
  const session={async request(cmd,args){
    if (cmd==='AUTHORIZE') {
      challenge=args.code_challenge;
      assert.deepEqual(args.scope,scopes);
      return {code:'fixture-code'};
    }
    assert.equal(cmd,'AUTHENTICATE');
    assert.equal(args.access_token,'fixture-token');
    authenticated=true;
    return {application:{id:voiceDockId}, user:{id:'12345'},scopes,expires:new Date(Date.now()+60000).toISOString()};
  }};
  const exchange=async(url,{body,redirect})=>{
    assert.equal(url,'https://discord.com/api/oauth2/token');
    assert.equal(redirect,'error');
    assert.equal(body.get('redirect_uri'),defaultRedirect);
    assert.equal(createHash('sha256').update(body.get('code_verifier')).digest('base64url'),challenge);
    assert.equal(body.get('code'),'fixture-code');
    assert.equal(body.has('client_secret'),false);
    return {ok:true,json:async()=>({token_type:'Bearer',access_token:'fixture-token'})};
  };
  const auth=await authorize(session,{clientId:voiceDockId,redirectUri:defaultRedirect,scopes},exchange);
  assert.ok(authenticated);assert.equal(auth.selfId,'12345');
});

test('wrong authenticated application cannot publish a roster',async()=>{
  const session={async request(cmd){
    return cmd==='AUTHORIZE'?{code:'fixture'}:{application:{id:'other'},user:{id:'123'},scopes:['rpc']};
  }};
  await assert.rejects(authorize(session,{clientId:voiceDockId,redirectUri:defaultRedirect},
    async()=>({ok:true,json:async()=>({token_type:'Bearer',access_token:'test'})})),/一致/);
});

test('metadata wire frame contains UTF-8 length-prefixed members and no PCM',()=>{
  const row={id:'123',name:'声',avatar:'',speaking:true};
  const frame=metadataPacket([row]);
  assert.equal(frame.toString('ascii',0,4),'VDM1');
  assert.equal(frame.readUInt16LE(4),1);
  assert.equal(frame.length,6+2+3+2+3+2+1);
  assert.equal(frame.at(-1),1);
  assert.throws(()=>metadataPacket([row,row]),/ID/);
  assert.throws(()=>metadataPacket([{...row,id:'18446744073709551616'}]),/ID/);
});

test('heartbeat waits for an actual initial snapshot (including an empty one)',async()=>{
  const socket=new EventEmitter();
  const delivered=[];
  Object.assign(socket,{writable:true,write:packet=>delivered.push(packet),destroy:()=>socket.emit('close')});
  const publisher=publishMetadata(socket);
  try {
    await delay(200);
    assert.equal(delivered.length,0);
    publisher.update([]);
    await delay(180);
    assert.ok(delivered.length>=2);
    assert.ok(delivered.every(packet=>packet.length===6));
  } finally { publisher.close(); }
});

function voiceCall(initial=false) {
  const writes=[];
  let mute=initial;
  return {writes,session:{async request(cmd,args){
    if (cmd==='GET_SELECTED_VOICE_CHANNEL') return {id:'99',
      voice_states:[{user:{id:'123'},mute:false},{user:{id:'456'},mute}]};
    assert.equal(cmd,'SET_USER_VOICE_SETTINGS');
    assert.deepEqual(Object.keys(args).sort(),['mute','user_id']);
    assert.equal(args.user_id,'456');
    writes.push(args.mute); mute=args.mute;
  }}};
}

test('one-peer mute test reads back both transitions and restores on interruption',async()=>{
  for (const interrupt of [false,true]) {
    const call=voiceCall();
    const result=probePeerMute(call.session,'123',async()=>{if(interrupt)throw Error('stopped');});
    if(interrupt) await assert.rejects(result,/stopped/); else await result;
    assert.deepEqual(call.writes,[true,false]);
  }
});

test('a rejected write is probed before restore, including a lost acknowledgement',async()=>{
  for (const changed of [false,true]) {
    const call=voiceCall();
    const session={request:async(cmd,args)=>{
      if (cmd==='SET_USER_VOICE_SETTINGS' && args.mute) {
        if(changed) await call.session.request(cmd,args);
        throw Error('lost or denied');
      }
      return call.session.request(cmd,args);
    }};
    await assert.rejects(probePeerMute(session,'123'),/lost or denied/);
    assert.deepEqual(call.writes,changed?[true,false]:[]);
  }
});

test('pre-muted, absent and ambiguous participants produce no writes',async()=>{
  const call=voiceCall(true);
  await assert.rejects(probePeerMute(call.session,'123'));
  assert.deepEqual(call.writes,[]);
  for(const channel of [null,{id:'99',voice_states:[]},{id:'99',voice_states:[
    {user:{id:'222'},mute:false},{user:{id:'333'},mute:false}]}]){
    await assert.rejects(probePeerMute({request(cmd){assert.equal(cmd,'GET_SELECTED_VOICE_CHANNEL');return channel;}},'123'),/1名/);
  }
});
