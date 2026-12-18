const ORIGIN = 'https://orbit-osu-connect.kind-owl-1483.chatgpt.site';
const CALLBACK = ORIGIN + '/osu/return';
const DESKTOP = 'http://127.0.0.1:39127/oauth/callback';
const COOKIE = '__Host-orbit_flow';
const utf8 = new TextEncoder(), decoder = new TextDecoder();
const hex = bytes => Array.from(new Uint8Array(bytes),x=>x.toString(16).padStart(2,'0')).join('').toUpperCase();
const random = () => hex(crypto.getRandomValues(new Uint8Array(32)));
const valid = v => typeof v === 'string' && /^[A-F0-9]{64}$/.test(v);
const unhex = s => Uint8Array.from(s.match(/../g),x=>parseInt(x,16));
const digest = async x => hex(await crypto.subtle.digest('SHA-256',x));
const hash = s => digest(utf8.encode(s));
function same(a,b) {
  if(!valid(a)||!valid(b))return false;
  let diff=0;
  for(let i=0;i<64;i++)diff|=a.charCodeAt(i)^b.charCodeAt(i);
  return diff===0;
}
function reply(status, body='', headers={}) {
  return new Response(body,{status,headers:{
    'Content-Type':'text/plain; charset=utf-8','Cache-Control':'private, no-store, max-age=0',
    'X-Content-Type-Options':'nosniff','Referrer-Policy':'no-referrer',
    'Content-Security-Policy':"default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'",
    'X-Robots-Tag':'noindex, nofollow',...headers}});
}
const json = o => reply(200,JSON.stringify(o),{'Content-Type':'application/json'});
const tokenURL='https://osu.ppy.sh/oauth/token';
// Construct only, with no credentials and no I/O. Some workerd compatibility
// dates reject redirect:"error" before the token POST ever reaches osu!.
function redirectSupport(){
  try {return new Request(tokenURL,{redirect:'error'}).redirect==='error';}
  catch {return false;}
}
async function tokenFailure(db,status,error){
  // A bounded counter per failure type, cleared by the existing expiry sweep.
  // Never store response text, credentials, grant codes, URLs or player identifiers.
  try {
    await db.prepare('INSERT INTO orbit_limits VALUES (?,1,?) ON CONFLICT(bucket) DO UPDATE SET calls=calls+1, expires=excluded.expires')
      .bind('failure:'+error,Math.floor(Date.now()/1000)+600).run();
  } catch { /* Diagnostics must never interrupt the response. */ }
  return reply(status,JSON.stringify({error}),{'Content-Type':'application/json'});
}
const bounce = (url,cookie) => reply(302,'',{Location:url,'Set-Cookie':COOKIE+'='+cookie+'; Path=/; Secure; HttpOnly; SameSite=Lax; Max-Age='+(cookie?480:0)});
async function makeVault(secret) {
  const key = await crypto.subtle.importKey('raw',unhex(secret),'AES-GCM',false,['encrypt','decrypt']);
  const options=(iv,name)=>({name:'AES-GCM', iv, additionalData:utf8.encode('orbit/v1/'+name)});
  return {
    async seal(data,name){
      const iv=crypto.getRandomValues(new Uint8Array(12));
      const bytes=await crypto.subtle.encrypt(options(iv,name),key,utf8.encode(JSON.stringify(data)));
      return hex(iv)+btoa(String.fromCharCode(...new Uint8Array(bytes)));
    },
    async open(sealed,name){
      if(typeof sealed!=='string'||sealed.length>32768||!/^[0-9A-F]{24}/.test(sealed))throw Error();
      const bytes=Uint8Array.from(atob(sealed.slice(24)),c=>c.charCodeAt(0));
      const raw=await crypto.subtle.decrypt(options(unhex(sealed.slice(0,24)),name),key,bytes);
      return JSON.parse(decoder.decode(raw));
    }
  };
}
async function mac(secret,s){
  const key=await crypto.subtle.importKey('raw',utf8.encode('orbit/refresh/'+secret),{name:'HMAC',hash:'SHA-256'},false,['sign']);
  return hex(await crypto.subtle.sign('HMAC',key,utf8.encode(s)));
}
async function readForm(req){
  if(req.headers.has('origin') || req.headers.get('content-type')?.split(';')[0] !== 'application/x-www-form-urlencoded') return null;
  if(Number(req.headers.get('content-length'))>32768||!req.body)return null;
  const input=req.body.getReader(), parts=[];
  let len=0;
  for(;;){
    const {done,value}=await input.read();if(done)break;
    if((len+=value.length)>32768){await input.cancel();return null;}
    parts.push(value);
  }
  return new URLSearchParams(await new Blob(parts).text());
}
async function underLimit(db,req,secret,group,now) {
  const ip=req.headers.get('CF-Connecting-IP')||'shared';
  const slot=Math.floor(now/60);
  const key=await hash(secret+':'+slot+':'+group+':'+ip);
  const result=await db.prepare('INSERT INTO orbit_limits VALUES (?,1,?) ON CONFLICT(bucket) DO UPDATE SET calls=calls+1 RETURNING calls')
    .bind(key,now+120).first();
  if(result.calls===1){
    await db.batch([db.prepare('DELETE FROM orbit_limits WHERE expires < ?').bind(now),db.prepare('DELETE FROM orbit_ticket WHERE expires < ?').bind(now)]);
  }
  return result.calls <= (ip==='shared'?180:45);
}
async function dispatch(req,env) {
  const u=new URL(req.url), p=u.pathname, db=env.DB, now=Math.floor(Date.now()/1000);
  if(req.method==='GET'&&p==='/')return reply(200,'Orbit for Windows\n\nStart sign-in from the Orbit desktop app. Approve access only on osu.ppy.sh.\n\nThis service exchanges authorization codes and refresh tokens for Orbit. It does not collect scores or replays. Temporary tickets expire after 60 seconds. Use Settings in Orbit to disconnect.');
  if(!['/health','/activate','/start','/osu/return','/exchange','/refresh'].includes(p))return reply(404);
  if(!db||!/^[a-f0-9]{64}$/i.test(env.ORBIT_KEY))return reply(503,'Service unavailable.');
  const row=await db.prepare('SELECT sealed FROM orbit_app WHERE id=1').first();
  if(p==='/health')return json({service:'Orbit',ready:!!row,version:2,redirectErrorSupported:redirectSupport()});
  const vault=await makeVault(env.ORBIT_KEY);
  if(p==='/activate'){
    if(req.method!=='POST'||row)return reply(404);
    const proof=req.headers.get('X-Orbit-Activation');
    if(!valid(proof)||!same(await digest(unhex(proof)),env.PUBLISHER_DIGEST))return reply(403);
    const fields=await readForm(req);
    const id=fields?.get('client_id'),secret=fields?.get('client_secret');
    if(!/^[1-9]\d{0,9}$/.test(id)||!secret||!/^[\x21-\x7e]{16,512}$/.test(secret))return reply(400);
    const sealed=await vault.seal({id,secret},'publisher');
    const inserted=await db.prepare('INSERT OR IGNORE INTO orbit_app (id,sealed) VALUES (1,?)').bind(sealed).run();
    return inserted.meta.changes===1?json({saved:true}):reply(409);
  }
  if(!row)return reply(503,'Orbit sign-in is waiting for its publisher to finish the osu! registration. Local tracking is available in the desktop app.');
  const app=await vault.open(row.sealed,'publisher');
  if(p==='/start'&&req.method==='GET'){
    const state=u.searchParams.get('state'),challenge=u.searchParams.get('challenge');
    if(!valid(state)||!valid(challenge))return reply(400);
    if(!await underLimit(db,req,env.ORBIT_KEY,'start',now))return reply(429);
    const upstream=random();
    const cookie=await vault.seal({state,challenge,upstream,expires:now+480},'browser');
    const query=new URLSearchParams({client_id:app.id,redirect_uri:CALLBACK,response_type:'code',scope:'public identify',state:upstream});
    return bounce('https://osu.ppy.sh/oauth/authorize?'+query,cookie);
  }
  if(p==='/osu/return'&&req.method==='GET'){
    let flow;
    try{
      const value=(req.headers.get('Cookie')||'').split(';').map(x=>x.trim()).find(x=>x.startsWith(COOKIE+'='));
      flow=await vault.open(value.slice(COOKIE.length+1),'browser');
    }catch{return reply(400,'Start again from Orbit.');}
    if(flow.expires<=now||!same(u.searchParams.get('state'),flow.upstream))return reply(400,'This request expired. Start again from Orbit.');
    const local=DESKTOP+'?state='+flow.state, code=u.searchParams.get('code');
    if(!code||code.length>8192||u.searchParams.has('error'))return bounce(local+'&error=access_denied','');
    if(!await underLimit(db,req,env.ORBIT_KEY,'return',now))return reply(429);
    const ticket=random(),lookup=await hash(ticket);
    const sealed=await vault.seal(code,'grant/'+lookup);
    await db.prepare('INSERT INTO orbit_ticket VALUES (?,?,?,?)').bind(lookup,flow.challenge,sealed,now+60).run();
    return bounce(local+'&code='+ticket,'');
  }
  if(!['/exchange','/refresh'].includes(p)||req.method!=='POST')return reply(405);
  const form=await readForm(req);
  if(!form)return reply(400);
  if(!await underLimit(db,req,env.ORBIT_KEY,'token',now))return tokenFailure(db,429,'rate_limit');
  const data={client_id:app.id,client_secret:app.secret};
  if(p==='/exchange'){
    const ticket=form.get('ticket'), verifier=form.get('verifier');
    if(!valid(ticket)||!valid(verifier))return reply(400);
    const lookup=await hash(ticket);
    const grant=await db.prepare('DELETE FROM orbit_ticket WHERE digest=? AND verifier=? AND expires>? RETURNING sealed')
      .bind(lookup,await hash(verifier),now).first();
    if(!grant)return tokenFailure(db,400,'invalid_ticket');
    data.grant_type='authorization_code';data.redirect_uri=CALLBACK;
    data.code=await vault.open(grant.sealed,'grant/'+lookup);
  }else{
    const signed=form.get('refresh_token')||'', raw=signed.slice(65);
    if(!raw||raw.length>16384||signed[64]!=='.'||!same(signed.slice(0,64),await mac(env.ORBIT_KEY,raw)))return reply(400);
    data.grant_type='refresh_token';data.refresh_token=raw;
  }
  let result;
  try{
    // Explicitly reject 3xx without ever forwarding the form to another URL.
    result=await fetch(tokenURL,{method:'POST',redirect:'manual',
      headers:{Accept:'application/json','Content-Type':'application/x-www-form-urlencoded','User-Agent':'Orbit-Login/1.0'},
      body:new URLSearchParams(data).toString(),signal:AbortSignal.timeout(15000)});
  }catch{return tokenFailure(db,502,'upstream_unavailable');}
  if(result.status>=300&&result.status<400)return tokenFailure(db,502,'upstream_blocked');
  if(result.status===429)return tokenFailure(db,429,'rate_limit');
  if(result.status===403)return tokenFailure(db,502,'upstream_blocked');
  let payload;
  try{payload=await result.json();}catch{return tokenFailure(db,502,'upstream_unavailable');}
  if(!result.ok){
    if(payload?.error==='invalid_client')return tokenFailure(db,502,'invalid_client');
    if(payload?.error==='invalid_grant')return tokenFailure(db,400,'invalid_grant');
    if([400,401,422].includes(result.status))return tokenFailure(db,400,'invalid_request');
    return tokenFailure(db,502,'upstream_unavailable');
  }
  const {access_token,expires_in,refresh_token}=payload||{};
  if(typeof access_token!=='string'||!access_token||typeof refresh_token!=='string'||!refresh_token||
    !Number.isSafeInteger(Number(expires_in))||Number(expires_in)<=0)return tokenFailure(db,502,'incomplete_token');
  return json({access_token,token_type:'Bearer',expires_in:Number(expires_in),refresh_token:(await mac(env.ORBIT_KEY,refresh_token))+'.'+refresh_token});
}
export default {
  async fetch(req,env) {
    try{return await dispatch(req,env);}
    catch{return reply(502,'Could not complete sign-in. Return to Orbit and try again.');}
  }
};
