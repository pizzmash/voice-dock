import { createHash, randomBytes } from 'node:crypto';

export const voiceDockId = '1579131076796883156';
export const defaultRedirect = 'http://127.0.0.1:43821/callback';

export async function authorize(session, options, exchange = fetch) {
  const { clientId, redirectUri } = options;
  const required = options.scopes ?? ['rpc'];
  const verifier = randomBytes(48).toString('base64url');
  const challenge = createHash('sha256').update(verifier).digest('base64url');
  const args = { client_id: clientId, scope: required, response_type: 'code',
    code_challenge: challenge, code_challenge_method: 'S256' };
  const { code } = options.getCode ? await options.getCode(args, redirectUri) :
    await session.request('AUTHORIZE', args);
  if (typeof code !== 'string' || !code) throw new Error('Discordから認可コードを取得できません');
  const body = new URLSearchParams({ grant_type: 'authorization_code', client_id: clientId,
    code, code_verifier: verifier, redirect_uri: redirectUri });
  const response = await exchange('https://discord.com/api/oauth2/token', {
    method: 'POST', body, redirect: 'error', signal: AbortSignal.timeout(12000)
  });
  if (!response.ok) {
    const data = await response.json().catch(() => ({}));
    const reason = ['invalid_client','invalid_grant','invalid_scope','invalid_request','unauthorized_client']
      .includes(data.error) ? ' / ' + data.error : '';
    throw new Error('OAuthコード交換に失敗しました（HTTP ' + response.status + reason + '）');
  }
  const token = await response.json();
  if (token.token_type?.toLowerCase() !== 'bearer' || typeof token.access_token !== 'string' || !token.access_token)
    throw new Error('OAuth応答の形式を検証できません');
  const auth = await session.request('AUTHENTICATE', { access_token: token.access_token });
  if (auth?.application?.id !== clientId || !/^[1-9]\d{0,19}$/.test(auth?.user?.id) ||
      !Array.isArray(auth?.scopes) || required.some(scope => !auth.scopes.includes(scope)))
    throw new Error('認可されたアプリ、ユーザー、またはスコープが一致しません');
  const expires = Date.parse(auth.expires);
  if (!Number.isFinite(expires) || expires <= Date.now()) throw new Error('認可の有効期限を確認できません');
  return { selfId: auth.user.id, expires };
}
