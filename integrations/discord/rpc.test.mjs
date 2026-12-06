import test from 'node:test';
import assert from 'node:assert/strict';
import {EventEmitter, once} from 'node:events';
import {RpcSession,openRpc} from './rpc.mjs';

const appId='10000000000000001'; // Used exclusively against the in-memory peer.
function frame(body, op=1) {
  const payload = Buffer.isBuffer(body)?body:Buffer.from(JSON.stringify(body));
  const header = Buffer.alloc(8);
  header.writeUInt32LE(op,0);
  header.writeUInt32LE(payload.length,4);
  return Buffer.concat([header,payload]);
}
class Peer extends EventEmitter {
  packets=[];
  write(packet) { this.packets.push(Buffer.from(packet)); }
  destroy() {this.destroyed=true;}
  last(){return JSON.parse(this.packets.at(-1).subarray(8));}
  send(body) {this.emit('data',frame(body));}
}
async function start(t) {
  const peer=new Peer();
  const rpc=new RpcSession(peer,{requestTimeoutMs:250});
  t.after(()=>rpc.close());
  const ready=rpc.handshake(appId);
  assert.equal(peer.packets.length,1);
  assert.equal(peer.packets[0].readUInt32LE(0),0);
  assert.deepEqual(peer.last(),{v:1,client_id:appId});
  const packet=frame({cmd:'DISPATCH',evt:'READY',data:{v:1}});
  for (const byte of packet) peer.emit('data',Buffer.from([byte]));
  await ready;
  return {peer,rpc};
}

test('fragmented READY, concurrent out-of-order responses, dispatch, raw ping', async t=>{
  const {rpc,peer}=await start(t);
  const pendingA=rpc.request('GET_SELECTED_VOICE_CHANNEL');
  const a=peer.last();
  const pendingB=rpc.request('SUBSCRIBE',{channel_id:'test'},'SPEAKING_START');
  const b=peer.last();
  const event={cmd:'DISPATCH',evt:'SPEAKING_START',data:{user_id:'test'}};
  const dispatch=once(rpc,'dispatch');
  const ping=Buffer.from([1,4,9]);
  peer.emit('data',Buffer.concat([
    frame({cmd:'SUBSCRIBE',nonce:b.nonce,evt:'SPEAKING_START',data:{evt:'SPEAKING_START'}}),
    frame(event),frame(ping,3),frame({...a,nonce:'stale',data:'unmatched'}),frame({...a,data:null})]));
  assert.deepEqual(await dispatch,[event]);
  assert.deepEqual(await pendingB,{evt:'SPEAKING_START'});
  assert.equal(await pendingA,null);
  assert.notEqual(a.nonce,b.nonce);
  assert.equal(b.evt,'SPEAKING_START');
  assert.equal(peer.packets.at(-1).readUInt32LE(0),4);
  assert.deepEqual(peer.packets.at(-1).subarray(8),ping);
});
test('remote ERROR returns code without echoing error detail',async t=>{
  const {rpc,peer}=await start(t);
  const result=rpc.request('AUTHENTICATE',{access_token:'not-a-token'});
  peer.send({...peer.last(),evt:'ERROR',data:{code:4006,message:'private-response'}});
  await assert.rejects(result,e=>e.code===4006 && !e.message.includes('private-response'));
});
test('oversized frame closes without reading its body and rejects all pending requests',async t=>{
  const {rpc,peer}=await start(t);
  const result=rpc.request('GET_SELECTED_VOICE_CHANNEL');
  const header=Buffer.alloc(8);header.writeUInt32LE(1);header.writeUInt32LE(2**21,4);
  peer.emit('data',header);
  await assert.rejects(result,/Invalid Discord RPC frame/);
  assert.equal(peer.destroyed,true);
});
test('request timeout closes the session',async t=>{
  const {rpc,peer}=await start(t);
  await assert.rejects(rpc.request('GET_SELECTED_VOICE_CHANNEL'),/timed out/);
  assert.equal(peer.destroyed,true);
  await assert.rejects(rpc.request('GET_SELECTED_VOICE_CHANNEL'),/not ready/);
});
test('numeric CLOSE code preserved; disconnect event emitted once',async t=>{
  const {rpc,peer}=await start(t);
  let count=0;
  rpc.on('disconnect',()=>count++);
  const pending=rpc.request('GET_SELECTED_VOICE_CHANNEL');
  peer.emit('data',frame({code:4000,message:'example'},2));
  rpc.close();
  await assert.rejects(pending,e=>e.code===4000);
  assert.equal(count,1);
});
test('rejects wrong READY version and invalid application id',async()=>{
  const peer=new Peer(), rpc=new RpcSession(peer);
  const ready=rpc.handshake(appId);
  peer.send({cmd:'DISPATCH',evt:'READY',data:{v:2}});
  await assert.rejects(ready,/Invalid Discord RPC frame/);
  await assert.rejects(openRpc('not-a-real-app-id'),/registered/);
});
test('OAuth diagnostics distinguish redirect and scope failures without exposing payloads', async t => {
  const { rpc, peer } = await start(t);
  const samples = [
    ['Missing "redirect_uri" in request', 'redirect-missing-in-request'],
    ['Redirect URI cannot be used in the RPC OAuth2 Authorization flow', 'redirect-forbidden-in-rpc'],
    ['invalid_scope', 'unsupported-scope']
  ];
  for (const [message, reason] of samples) {
    const result = rpc.request('AUTHORIZE');
    peer.send({ ...peer.last(), evt: 'ERROR', data: { code: 5000, message, detail: 'private' } });
    await assert.rejects(result, error => error.code === 5000 && error.reason === reason &&
      !error.message.includes('private') && !error.message.includes(message));
  }
});
