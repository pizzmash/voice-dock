import { createHash, randomBytes } from 'node:crypto';
import { authorize, defaultRedirect } from './auth.mjs';
import { openRpc } from './rpc.mjs';

const [clientId, scopeList, ...flags] = process.argv.slice(2);
const scopes = scopeList ? scopeList.split(',') : [];
const supported = ['rpc', 'rpc.voice.read', 'rpc.voice.write', 'identify'];
const silent = flags.includes('--silent');
const authenticate = flags.includes('--authenticate');

if (scopes.some(scope => !supported.includes(scope)) ||
    flags.some(flag => !['--silent', '--authenticate'].includes(flag))) {
  throw new Error('Usage: node rpc-access-probe.mjs APP_ID [SCOPE[,SCOPE...] [--silent] [--authenticate]]');
}

function outcome(error) {
  return [error.message, error.code, error.reason].filter(Boolean).join(' ');
}

async function checkAccess(rpc, authenticated) {
  const commands = ['GET_SELECTED_VOICE_CHANNEL', 'GET_VOICE_SETTINGS'];
  if (authenticated) commands.push('SUBSCRIBE');
  for (const cmd of commands) {
    const event = cmd === 'SUBSCRIBE' ? 'VOICE_CHANNEL_SELECT' : undefined;
    const label = [cmd, event, authenticated ? undefined : 'before AUTHENTICATE'].filter(Boolean).join(' ');
    try {
      const data = await rpc.request(cmd, {}, event);
      let detail = '';
      if (cmd === 'GET_SELECTED_VOICE_CHANNEL') {
        if (data === null) detail = '; no call';
        else if (Array.isArray(data?.voice_states)) detail = '; voice state count ' + data.voice_states.length;
        else detail = '; unexpected response shape';
      }
      console.log(label + ' succeeded' + detail);
      if (event) await rpc.request('UNSUBSCRIBE', {}, event);
    } catch (error) {
      console.log(label + ': ' + outcome(error));
    }
  }
}

let rpc;
try {
  rpc = await openRpc(clientId);
  console.log('READY accepted');
  if (!scopes.length) {
    await checkAccess(rpc, false);
  } else {
    const getCode = args => rpc.request('AUTHORIZE', silent ? { ...args, prompt: 'none' } : args);
    console.log('AUTHORIZE ' + scopes.join(',') + ' (' + (silent ? 'prompt=none' : 'interactive') + ')');
    if (authenticate) {
      // The official token exchange and RPC authentication keep credentials in memory.
      await authorize(rpc, { clientId, redirectUri: defaultRedirect, scopes, getCode });
      console.log('Token exchange and AUTHENTICATE verified');
      await checkAccess(rpc, true);
    } else {
      const verifier = randomBytes(32).toString('base64url');
      const result = await getCode({
        client_id: clientId, scope: scopes, response_type: 'code',
        code_challenge: createHash('sha256').update(verifier).digest('base64url'),
        code_challenge_method: 'S256'
      });
      console.log('AUTHORIZE: ' + (typeof result?.code === 'string' ? 'code issued, not retained' : 'no code'));
    }
  }
} catch (error) {
  console.error(outcome(error));
  process.exitCode = 1;
} finally {
  rpc?.close();
}
