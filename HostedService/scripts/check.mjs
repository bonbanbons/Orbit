import assert from 'node:assert/strict';
import {DatabaseSync} from 'node:sqlite';
import {readFileSync} from 'node:fs';
import worker from '../worker/index.js';
import {createHash,randomBytes} from 'node:crypto';
const db=new DatabaseSync(':memory:');
db.exec(readFileSync('drizzle/0000_orbit.sql','utf8'));
const key=()=>randomBytes(32).toString('hex').toUpperCase();
const sha=x=>createHash('sha256').update(x).digest('hex').toUpperCase();
const activation=key();
const env={ORBIT_KEY:key(),PUBLISHER_DIGEST:sha(Buffer.from(activation,'hex')),DB:{
  prepare(sql){const stmt=db.prepare(sql);let args=[];return {
    bind(...a){args=a;return this},first(){return stmt.get(...args)},run(){return {meta:stmt.run(...args)}}
  }},batch:values=>values.map(v=>v.run())
}};
const fakeSecret=key(),base='https://example.org';
let hits=0, override=null;
global.fetch=async (url,opts)=>{
  assert.equal(url,'https://osu.ppy.sh/oauth/token');hits++;
  assert.equal(opts.redirect,'manual');
  const request=new Request(url,opts);
  const body=await request.formData();
  assert.equal(body.get('client_secret'),fakeSecret);
  if(body.get('grant_type')==='authorization_code')assert.equal(body.get('code'),'private-grant');
  else assert.equal(body.get('refresh_token'),'private-refresh');
  if(override)return override();
  return Response.json({access_token:'test-access',refresh_token:'private-refresh',expires_in:3600});
};
const get=(path,cookie='')=>worker.fetch(new Request(base+path,{headers:{Cookie:cookie}}),env);
const post=(path,obj,headers={})=>worker.fetch(new Request(base+path,{method:'POST',headers,body:new URLSearchParams(obj)}),env);
assert.equal((await (await get('/health')).json()).ready,false);
const creds={client_id:123,client_secret:fakeSecret};
assert.equal((await post('/activate',creds)).status,403);
const proof={'X-Orbit-Activation':activation};
assert.equal((await post('/activate',creds,proof)).status,200);
assert.equal((await post('/activate',creds,proof)).status,404);
assert.ok(!db.prepare('SELECT sealed FROM orbit_app').get().sealed.includes(fakeSecret));
assert.equal((await (await get('/health')).json()).ready,true);
const state=key(),verifier=key();
const start=await get('/start?state='+state+'&challenge='+sha(verifier));
const redirect=new URL(start.headers.get('location'));
assert.equal(redirect.origin,'https://osu.ppy.sh');
const cookie=start.headers.get('set-cookie').split(';')[0];
const path='/osu/return?state='+redirect.searchParams.get('state')+'&code=private-grant';
assert.equal((await get(path)).status,400);
assert.equal((await get(path.replace('state=','state=BAD'),cookie)).status,400);
const finish=await get(path,cookie);
const back=new URL(finish.headers.get('location'));
assert.equal(back.origin,'http://127.0.0.1:39127');
assert.equal(back.searchParams.get('state'),state);
const ticket=back.searchParams.get('code');
assert.ok(!back.href.includes('private-grant'));
assert.equal((await post('/exchange',{ticket,verifier:key()})).status,400);
const exchange=await post('/exchange',{ticket,verifier});
assert.equal(exchange.status,200);
const token=await exchange.json();
assert.equal((await post('/exchange',{ticket,verifier})).status,400);
assert.equal((await post('/refresh',{refresh_token:token.refresh_token+'Z'})).status,400);
assert.equal((await post('/refresh',{refresh_token:token.refresh_token})).status,200);
const timed=new URL((await get(path,cookie)).headers.get('location')).searchParams.get('code');
db.exec('UPDATE orbit_ticket SET expires=0');
assert.equal((await post('/exchange',{ticket:timed,verifier})).status,400);
assert.equal(hits,2);
for(const [make,status,error] of [
  [()=>Response.redirect('https://example.com/untrusted',307),502,'upstream_blocked'],
  [()=>Response.json({error:'invalid_client',message:fakeSecret},{status:401}),502,'invalid_client'],
  [()=>Response.json({error:'invalid_grant',message:fakeSecret},{status:400}),400,'invalid_grant'],
  [()=>new Response('challenge',{status:403}),502,'upstream_blocked'],
  [()=>new Response('',{status:429}),429,'rate_limit'],
  [()=>{throw Error(fakeSecret)},502,'upstream_unavailable'],
  [()=>Response.json({access_token:'missing_refresh'}),502,'incomplete_token']
]){
  override=make;
  const response=await post('/refresh',{refresh_token:token.refresh_token});
  assert.equal(response.status,status);
  assert.deepEqual(await response.json(),{error});
  assert.equal(response.headers.has('location'),false);
}
assert.equal(hits,9);
console.log('Passed manual redirect rejection, encoded POST, safe error categories and token failures');
console.log('Passed initial activation, sealed storage, browser binding, verifier, replay, expiration and refresh tests');
