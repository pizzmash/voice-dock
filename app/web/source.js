'use strict';
const [,key] = location.pathname.split('/');
const root = '/' + key;
const roster = document.querySelector('#roster');
let options, hidden, order;
const idList = name => (options.get(name) || '').split(',').map(id => id.trim()).filter(Boolean);
let priorQuery;
function configure(query) {
  if (query === priorQuery) return;
  priorQuery = query;
  options = new URLSearchParams(query);
  for (const [name, value] of new URLSearchParams(location.search)) options.set(name, value);
  const css = document.documentElement.style;
  function number(name, fallback, low, high) {
    const raw = options.get(name);
    const n = raw === null || raw === '' ? fallback : Number(raw);
    return Math.max(low, Math.min(high, Number.isFinite(n) ? n : fallback));
  }
  css.setProperty('--s', number('size',56,16,300)+'px');
  css.setProperty('--f', number('font',20,8,120)+'px');
  css.setProperty('--g', number('gap',12,0,120)+'px');
  css.setProperty('--quiet', number('opacity',.5,0,1));
  const color = options.get('color');
  if (/^#[0-9a-f]{6}$/i.test(color)) css.setProperty('--c', color);
  roster.style.flexDirection = options.get('layout') === 'row' ? 'row' : 'column';
  roster.classList.toggle('pulse',options.get('animation') !== 'none');
  hidden = new Set(idList('hide'));
  order = idList('order');
}
configure(location.search);
const nodes = new Map();
function draw(people) {
  if (!Array.isArray(people)) return;
  const rank = id => { const i=order.indexOf(id); return i<0 ? order.length : i; };
  const shown = people.filter(p => p && !hidden.has(String(p.id)) && (p.speaking || options.get('hideSilent') !== '1'));
  shown.sort((a,b) => rank(String(a.id)) - rank(String(b.id)));
  const retained = new Set();
  shown.forEach((p, index) => {
    const id=String(p.id), name=String(p.name || '?');
    retained.add(id);
    let el=nodes.get(id);
    if (!el) {
      el=document.createElement('div'); el.className='voice-user'; el.dataset.userId=id;
      const avatar=document.createElement('div');avatar.className='voice-avatar';
      const label=document.createElement('span');label.className='voice-name';
      el.append(avatar,label);nodes.set(id,el);
    }
    el.classList.toggle('speaking',!!p.speaking);
    const [avatar,label]=el.children;
    const url = /^(https:\/\/(cdn\.discordapp\.com|media\.discordapp\.net)\/[a-z0-9_/.?&=%-]+|data:image\/(png|jpeg|webp);base64,[a-z0-9+/=]+)$/i.test(p.avatar || '') ? p.avatar : '';
    avatar.style.backgroundImage=url?'url("'+url+'")':'none';
    avatar.textContent=url?'':Array.from(name)[0];
    label.hidden=options.get('names')==='0';label.textContent=name;
    if (roster.children[index] !== el) roster.insertBefore(el,roster.children[index] || null);
  });
  for (const [id,el] of nodes) if (!retained.has(id)) {el.remove();nodes.delete(id);}
}
let socket,timer,disposed=false,retry=250;
function connect() {
  socket=new WebSocket('ws://'+location.host+root+'/ws/overlay');
  socket.onopen=()=>{retry=250;};
  socket.onmessage=e=>{
    if(typeof e.data!=='string')return;
    const split=e.data.indexOf('\n'); if(split<0)return;
    try { configure(e.data.slice(0,split)); draw(JSON.parse(e.data.slice(split+1))); } catch {}
  };
  socket.onclose=()=>{
    draw([]);
    if(!disposed){timer=setTimeout(connect,retry);retry=Math.min(4000,retry*2);}
  };
}
connect();
addEventListener('pagehide',()=>{disposed=true;clearTimeout(timer);socket.close();});
