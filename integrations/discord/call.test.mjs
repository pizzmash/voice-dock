import { EventEmitter } from 'node:events';
import assert from 'node:assert/strict';
import test from 'node:test';
import {watchCall} from './call.mjs';

const state = (id,nick='') => ({user:{id,username:'Test '+id,avatar:null,discriminator:'0'},nick});
class Client extends EventEmitter {
  calls = [];
  snapshot = {id:'42',voice_states:[state('1'),state('2','Member'),state('3')]};
  hook = null;
  close() { this.emit('disconnect'); }
  async request(cmd,args={},evt) {
    this.calls.push({cmd,args,evt});
    if (this.hook) await this.hook(cmd,args,evt);
    return cmd === 'GET_SELECTED_VOICE_CHANNEL' ? structuredClone(this.snapshot) : {};
  }
  event(evt,data) { this.emit('dispatch',{cmd:'DISPATCH',evt,data}); }
}
const next = () => new Promise(resolve=>setImmediate(resolve));

test('attach to an existing call, independent speakers, membership, unsubscribe', async () => {
  const client = new Client();
  let roster;
  const stop = await watchCall(client,rows=>{ roster=rows; },'1');
  assert.deepEqual(roster.map(p=>p.id),['2','3']);
  assert.equal(roster[0].name,'Member');
  assert.match(roster[0].avatar,/embed\/avatars\/0\.png$/);
  client.event('SPEAKING_START',{user_id:'2'});
  client.event('SPEAKING_START',{user_id:'3'});
  assert.deepEqual(roster.map(p=>p.speaking),[true,true]);
  client.event('SPEAKING_STOP',{user_id:'2'});
  assert.deepEqual(roster.map(p=>p.speaking),[false,true]);
  client.event('VOICE_STATE_UPDATE',state('3','New name'));
  assert.equal(roster[1].name,'New name');
  assert.equal(roster[1].speaking,true);
  client.event('VOICE_STATE_DELETE',state('2'));
  client.event('VOICE_STATE_CREATE',state('2','Rejoined'));
  assert.deepEqual(roster.map(p=>p.speaking),[true,false]);
  await stop();
  assert.deepEqual(roster,[]);
  assert.equal(client.calls.filter(x=>x.cmd==='UNSUBSCRIBE').length,6);
  assert.equal(client.listenerCount('dispatch'),0);
});

test('late join after null current call, channel switch, immediate leave and disconnect', async ()=>{
  const client=new Client();client.snapshot=null;let roster;
  const stop=await watchCall(client,rows=>{roster=rows;},'1');
  assert.deepEqual(roster,[]);
  client.snapshot={id:'44',voice_states:[state('4')]};
  client.event('VOICE_CHANNEL_SELECT',{channel_id:'44',guild_id:null});
  await next();
  assert.deepEqual(roster.map(x=>x.id),['4']);
  client.snapshot={id:'45',voice_states:[state('5')]};
  client.event('VOICE_CHANNEL_SELECT',{channel_id:'45'});
  assert.deepEqual(roster,[]);
  client.event('VOICE_STATE_CREATE',state('4'));
  await next();
  client.event('VOICE_STATE_CREATE',{...state('4'),channel_id:'44'});
  assert.deepEqual(roster.map(x=>x.id),['5']);
  client.event('VOICE_CHANNEL_SELECT',{channel_id:null});
  assert.deepEqual(roster,[]);
  client.close();
  await stop();
});

test('abandoned async snapshot cannot overwrite a newer channel',async ()=>{
  const client=new Client(); let enter,release;
  const blocked=new Promise(resolve=>{enter=resolve;});
  const gate=new Promise(resolve=>{release=resolve;});
  let n=0; const rosters=[];
  client.hook=async cmd=>{if(cmd==='GET_SELECTED_VOICE_CHANNEL' && ++n===2){enter();await gate;}};
  const attaching=watchCall(client,rows=>{rosters.push(rows);},'1');
  await blocked;
  client.event('VOICE_CHANNEL_SELECT',{channel_id:'46'});
  client.event('SPEAKING_START',{user_id:'3'});
  client.snapshot={id:'46',voice_states:[state('6')]};release();
  const stop=await attaching;
  assert.deepEqual(rosters.filter(x=>x.length).map(x=>x.map(p=>p.id)),[['6']]);
  const firstOldUnsub=client.calls.findIndex(x=>x.cmd==='UNSUBSCRIBE' && x.args.channel_id==='42');
  const firstNewSub=client.calls.findIndex(x=>x.cmd==='SUBSCRIBE' && x.args.channel_id==='46');
  assert.ok(firstOldUnsub>=0 && firstOldUnsub<firstNewSub);
  await stop();
});

test('in-flight speaking survives the snapshot but early stale create cannot resurrect a leaver',async ()=>{
  const client=new Client();let roster;
  client.hook=(cmd,args,evt)=>{
    if(evt==='SPEAKING_STOP' && cmd==='SUBSCRIBE'){
      client.event('VOICE_STATE_CREATE',state('7'));
      client.event('SPEAKING_START',{user_id:'3'});
    }
  };
  const stop=await watchCall(client,rows=>{roster=rows;},'1');
  assert.deepEqual(roster.map(p=>[p.id,p.speaking]),[['2',false],['3',true]]);
  await stop();
});

test('permission error and explicit disconnect clear roster and handlers', async ()=>{
  const c=new Client();let roster;
  c.hook=(cmd,args,evt)=>{if(evt==='SPEAKING_START')throw Error('denied');};
  await assert.rejects(watchCall(c,x=>{roster=x;},'1'),/denied/);
  assert.deepEqual(roster,[]);assert.equal(c.listenerCount('dispatch'),0);
  c.hook=null;
  const stop=await watchCall(c,x=>{roster=x;},'1');
  c.close();assert.deepEqual(roster,[]);
  await stop();assert.equal(c.listenerCount('disconnect'),0);
});

test('an adapter refusing a later roster ends the session and clears local state', async () => {
  const client = new Client();
  let roster, ended = false;
  client.on('disconnect', () => { ended = true; });
  await watchCall(client, rows => {
    if (rows.length > 2) throw new RangeError('adapter capacity');
    roster = rows;
  }, '1');
  client.event('VOICE_STATE_CREATE', state('4'));
  assert.equal(ended, true);
  assert.deepEqual(roster, []);
  assert.equal(client.listenerCount('dispatch'), 0);
});
