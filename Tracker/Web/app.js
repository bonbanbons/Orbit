'use strict';
const $=s=>document.querySelector(s);
const esc=x=>String(x??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const ico=(n,size=18)=>'<svg class="icon" width="'+size+'" height="'+size+'" aria-hidden="true"><use href="/icons.svg#'+n+'"></use></svg>';
const btn=(action,name,icon='',css='',extra='')=>`<button type="button" class="btn ${css}" data-do="${action}" ${extra}>${icon?ico(icon,17):''}${name}</button>`;
const link=(url,name)=>`<a class="link" target="_blank" rel="noopener noreferrer" href="${esc(url)}">${name} ${ico('arrow-up-right',15)}</a>`;
const fmt=(n,d=0)=>n==null?'—':Number(n).toLocaleString('en-US',{minimumFractionDigits:d,maximumFractionDigits:d});
const pct=n=>n==null?'—':fmt(n,2)+'%';
const sec=t=>Math.floor(t/60000)+':'+String(Math.floor(t/1000)%60).padStart(2,'0');
const ago=date=>{const min=(Date.now()-new Date(date))/60000;return min<1?'Just now':min<60?Math.floor(min)+'m ago':min<1440?Math.floor(min/60)+'h ago':min<10080?Math.floor(min/1440)+'d ago':shortDate(date)};
const shortDate=d=>new Date(d).toLocaleDateString('en-US',{month:'short',day:'numeric'});
const full=d=>new Date(d).toLocaleString();
const option=(v,v0,t)=>`<option value="${esc(v)}" ${v==v0?'selected':''}>${esc(t)}</option>`;
const choices=(id,label,items,value)=>`<label class="select" aria-label="${esc(label)}"><select aria-label="${esc(label)}" id="${id}">${items.map(([v,t])=>option(v,value,t)).join('')}</select>${ico('chevron-down',15)}</label>`;
const tab=(act,v,label,on)=>`<button type="button" data-do="${act}" data-val="${v}" aria-pressed="${on}" class="${on?'active':''}">${label}</button>`;
const shell=$('#shell'),modal=$('#modal'),busy=$('#busy');
const pages=[['overview','Overview','layout-dashboard'],['plays','Replay lab','circle-play'],['maps','Beatmaps','audio-lines'],['pp','Gain pp','trending-up'],['training','Training studio','crosshair'],['guide','Field guide','book-open'],['settings','Settings','settings-2']];
let closed=false;let db,plays=[],range=[],users=[],person='',account,mastery,focus,skills,metric='Accuracy',limit=30,page='overview',detail=null,animation,graph,noticeTimeout,skill,practiceGroup=null,online=[],mode='suggested',viewLimit=25,search='',filter='all',mapPage=0,drill,mostPage=0,loading=false;
const address=new URL(location.href);
const model=p=>db.maps[p.hash]||{title:'Missing chart',artist:'Import a matching .osu file',version:p.hash.slice(0,8),stars:0,hash:p.hash};
const selected=()=>plays.find(p=>p.key===detail);
function notice(text,alert=false){const node=$('#message');node.textContent=text;node.className=alert?'show error':'show';clearTimeout(noticeTimeout);noticeTimeout=setTimeout(()=>node.className='',6000)}
async function request(path,body,blob=false){
 const opts={headers:{'X-Orbit':'1'}};
 if(body!==undefined){opts.method='POST';if(body instanceof FormData)opts.body=body;else{opts.body=JSON.stringify(body);opts.headers['Content-Type']='application/json'}}
 const result=await fetch('/api/'+path,opts);
 if(!result.ok)throw new Error((await result.json().catch(()=>({}))).error||'This request failed. Check the file size and try again.');
 return blob?result.blob():result.json();
}
async function run(text,fn){
 if(loading)return;
 loading=true;busy.hidden=false;busy.querySelector('span').textContent=text;
 const timer=setInterval(async()=>{try{const p=await request('status');if(p.progress&&!busy.hidden)busy.querySelector('span').textContent=p.progress}catch{}},750);
 try{await fn()}catch(e){notice(e.message,true);if(!db)shell.innerHTML='<main><h1>Could not open Orbit</h1><p>'+esc(e.message)+'</p>'+btn('retry','Try again','refresh-cw','primary')+'</main>'}
 finally{clearInterval(timer);busy.hidden=true;loading=false}
}
function compute(){
 const ids=new Map(db.plays.filter(p=>p.userId>0).map(p=>[p.user.toLowerCase(),p.userId]));
 if(db.player)ids.set(db.player.username.toLowerCase(),db.player.id);
 const key=p=>String(p.userId>0?p.userId:ids.get(p.user.toLowerCase())||p.user.toLowerCase());
 const counts=new Map();
 if(db.player)counts.set(String(db.player.id),{name:db.player.username,count:0});
 for(const p of db.plays){
    const k=key(p);if(!counts.has(k))counts.set(k,{name:p.user,count:0});counts.get(k).count++;
 }
 users=[...counts].sort((a,b)=>b[1].count-a[1].count);
 if(!counts.has(person))person=db.player?String(db.player.id):users[0]?.[0]||'';
 account=person===String(db.player?.id)?db.player:null;
 plays=db.plays.filter(p=>key(p)===person);range=plays.slice(0,limit||undefined);
 ({skills,focus}=priorities(range));mastery=assess(plays,db.maps);
 if(!skill)skill=focus.skill;
}
async function load(playback){db=await request('state');compute();render(playback)}
function reset(){skillRequest++;catalogKey='';skillTerm='';skillMessage='';skillCursor=null;skillStars='auto';practiceGroup=null;search='';filter='all';viewLimit=25;detail=null;mapPage=0;mostPage=0;online=[];mode='suggested';drill=null;skill=focus.skill}
function go(next){modal.close();reset();page=next;render();window.scrollTo(0,0);$('#content').focus({preventScroll:true})}
function nav([id,label,icon]){return `<button type="button" aria-label="${label}" title="${label}" data-do="nav" data-val="${id}" ${page===id?'aria-current="page"':''}>${ico(icon,19)}<span>${label}</span></button>`}
function render(playback){
 cancelAnimationFrame(animation);currentReview=null;if(!db)return;
 refreshOverview=false;
 watchDownloads();
 const title=pages.find(p=>p[0]===page)[1];
 const user=users.find(x=>x[0]===person)?.[1].name||'Local';
 document.title=title+' — Orbit';
 shell.innerHTML=`<aside>
  <button class="brand" type="button" data-do="nav" data-val="overview" aria-label="Orbit overview"><img width="42" height="42" alt="" src="/logo.svg"><b>Orbit</b></button>
  <button type="button" id="menu-toggle" aria-controls="destinations" aria-expanded="false">Menu ${ico('chevron-down',16)}</button>
  <div id="destinations">
  <nav aria-label="Main">${pages.slice(0,5).map(nav).join('')}</nav>
  <div class="railfoot">
  ${db.updates?.state==='ready'?btn('nav','Update ready','download','plain more','id="update-ready" data-val="settings"'):''}
  ${db.hosted&&!db.connected&&!(page==='overview'&&!plays.length)&&page!=='settings'?btn('hosted','Connect osu!','link','secondary accountBtn','aria-label="Connect osu!" title="Connect osu!"'):''}<section class="source"><strong>osu!standard</strong><p id="source-summary">${sourceSummary()}</p></section>
  <nav aria-label="Resources">${pages.slice(5).map(nav).join('')}</nav>
  <button type="button" class="profile" aria-label="Choose player profile, ${esc(user)}" title="Choose player profile" data-do="profile"><span class="avatar">${esc(user.slice(0,1).toUpperCase())}</span><span><strong>${esc(user)}</strong><small>${account?(db.connected?'Connected':'Offline'):'Local profile'}</small></span>${ico('chevrons-up-down',16)}</button>
  </div></div></aside>
  <main id="content" tabindex="-1">
   <header><h1>${title}</h1><div class="row tools">
   ${page==='overview'&&plays.length?choices('range','Displayed plays',[[10,'Last 10 plays'],[30,'Last 30 plays'],[100,'Last 100 plays'],[0,'All plays']],limit):''}
   ${btn('import','Import','upload','secondary')}${btn('sync','<span id="sync-label">'+(db.syncStatus?.running?'Syncing…':'Sync now')+'</span>','refresh-cw','secondary')}</div></header>
   <div id="folder-notices" class="note" ${db.notices.length?'':'hidden'}>${esc(db.notices.join(' '))}</div>
   ${({overview,plays:replayLab,maps:beatmaps,pp:ppView,training,settings,guide})[page]()}
  </main>`;
 if(page==='overview'&&range.length)attachGraph();
 if(page==='plays'&&detail)openReplay(selected(),playback);
 if(page==='training')updateStudio();
 if(page==='pp')attachPP();
 if(page==='maps')loadSkillCatalog();
}
function popup(title,html){modal.innerHTML=`<div class="row spread"><h2 id="dialog-title">${title}</h2>${btn('close', '', 'x','plain','aria-label="Close"')}</div>${html}`;if(!modal.open)modal.showModal()}
function cover(m){return m.hasCover?`<span class="cover" style="background-image:url('/cover/${m.hash}')"></span>`:'<span class="cover">'+ico('music-2')+'</span>'}
function grade(p){const g=esc(p.grade.replace(/^X/,'SS'));return `<i class="grade g${g[0]}">${g}</i>`}
function song(m,sub){return `<span class="song">${cover(m)}<span class="clip" title="${esc(m.title)} [${esc(m.version)}]"><strong>${esc(m.title)}</strong><small>${sub||esc(m.artist)+' ['+esc(m.version)+']'}</small></span></span>`}
function empty(title,body,actions=''){return `<div class="empty"><div class="badge">${ico('scan-line',27)}</div><h2>${title}</h2><p>${body}</p><div class="row center">${actions}</div></div>`}
function playsTable(rows,short=false){
 if(!rows.length)return empty('No matching plays','Try a different search or filter.');
 return `<div class="tablebox"><table aria-label="${short?'Recent plays':'Play history'}"><thead><tr><th>Map</th><th>Grade</th><th>Accuracy</th>${short?'':'<th>Mods</th><th>Combo</th>'}<th>Misses</th>${short?'':'<th>pp</th><th>Replay</th>'}<th>Played</th><th aria-label="View"></th></tr></thead><tbody>
 ${rows.map(p=>{const m=model(p);return `<tr data-do="replay" data-val="${p.key}"><td><button type="button" class="plain">${song(m,esc(m.version)+(m.stars?'  '+fmt(m.stars,2)+' ★':''))}</button></td><td>${grade(p)}</td><td>${pct(p.accuracy)}</td>${short?'':'<td>'+esc(modText(p))+'</td><td>'+fmt(p.combo)+'×</td>'}<td>${p.misses}</td>${short?'':'<td>'+fmt(p.pp,1)+'</td><td>'+replayLabel(p)+'</td>'}<td title="${esc(full(p.date))}">${ago(p.date)}</td><td>${ico('chevron-right',15)}</td></tr>`}).join('')}</tbody></table></div>`;
}
function pathLine(values,w,h,pad=0,lo=values.reduce((a,b)=>Math.min(a,b),Infinity),hi=values.reduce((a,b)=>Math.max(a,b),-Infinity)){
 const pts=values.map((v,i)=>[values.length===1?w/2:i*w/(values.length-1),pad+(h-2*pad)*(hi===lo?.5:(hi-v)/(hi-lo))]);
 let d='M'+pts[0]?.join(',');
 for(let i=1;i<pts.length;i++){
  const a=pts[i-1],b=pts[i],dx=(b[0]-a[0])*.39;
  d+=' C'+(a[0]+dx)+','+a[1]+' '+(b[0]-dx)+','+b[1]+' '+b.join(',');
 }
 return {d,pts};
}
function stat(title,value,series,unit=''){
 const samples=series.filter(Number.isFinite).reverse();
 const values=samples.length<=64?samples:Array.from({length:64},(_,i)=>samples[Math.round(i*(samples.length-1)/63)]);
 const {d}=pathLine(values,100,33,3);
 const iconsByName={'Avg. accuracy':'target','Avg. misses':'crosshair','Best combo':'zap','Unstable rate':'activity'};
 const icon=iconsByName[title]||'activity';
 return `<article class="stat"><div class="row"><span class="stat-icon">${ico(icon,19)}</span>${title}</div>
 <div class="row spread"><b>${value}<em>${unit}</em></b></div>
 ${values.length>1?`<svg class="spark" viewBox="0 0 100 40" preserveAspectRatio="none" aria-hidden="true"><defs><linearGradient id="g-${icon}" x1="0%" y1="0%" x2="0%" y2="100%"><stop stop-color="currentColor" stop-opacity=".4"/><stop offset="1" stop-color="currentColor" stop-opacity="0"/></linearGradient></defs><path d="${d} L100,40 H0Z" fill="url(#g-${icon})"/><path d="${d}" fill="none" stroke="currentColor" stroke-width="1.65" vector-effect="non-scaling-stroke"/></svg>`:''}</article>`;
}
function art(){
 const targets=[[34,85,23],[105,38,26],[176,89,22]];
 return `<svg class="art" viewBox="0 -11 210 141" aria-hidden="true">
  <path d="M34 85 105 38 176 89" fill="none" stroke="currentColor" stroke-width="3" stroke-dasharray="1 8" stroke-linecap="round"/>
  <g fill="none" stroke="var(--white)" stroke-width="1.6">
    <circle cx="105" cy="38" r="38" stroke-opacity=".8"/><circle cx="105" cy="38" r="48" stroke-opacity=".45"/>
  </g>
  ${targets.map(([x,y,r],i)=>`<g transform="translate(${x} ${y})"><circle r="${r+3}" stroke="var(--white)" stroke-width="3" fill="none"/><circle r="${r}" fill="${i===1?'var(--lime)':'var(--deep)'}"/><text y="7" text-anchor="middle" font-size="21" font-weight="700" fill="${i===1?'var(--deep)':'var(--white)'}">${i+1}</text></g>`).join('')}</svg>`;
}
function skillList(items,priority=focus.skill){return `<div class="skills">${items.map(s=>`<button type="button" data-do="skill" data-val="${s.skill}" title="Inspect ${s.skill}" class="${s.skill===priority&&s.rate!=null?'priority':''}">${ico(icons[s.skill],17)}<span>${s.skill}</span><span class="bar"><i style="width:${s.rate||0}%"></i></span><b>${s.rate==null?'—':fmt(s.rate,1)+'%'}</b></button>`).join('')}</div>`}
function practiceCard(studio=false){
 const name=studio?skill:focus.skill;
 const opportunities=focus.notes-focus.clean;
 const details=!focus.notes?'Import a replay to set your first practice goal.':
   opportunities?`<strong>${fmt(opportunities)} of ${fmt(focus.notes)}</strong> ${patternText[name]} ${name==='Sliders'?'missed the Great window or showed a possible release.':'had no on-target press in the 300 window.'}`:
   `All ${fmt(focus.notes)} ${patternText[name]} landed in the 300 timing window.`;
 return `<section class="card focus">
    <div class="row spread"><div class="focus-label">${ico(studio?'audio-lines':'crosshair',17)}${studio?'Practice pack':'Practice focus'}</div>
     <span class="focus-count">${studio?'3 difficulties':focus.samples?fmt(focus.samples)+(focus.samples===1?' replay':' replays'):''}</span></div>
    <div class="focus-main"><h2>${name}</h2>${art()}</div>
    ${studio?'<p id="studio-summary"></p>':'<p>'+details+'</p>'}
    ${studio?btn('generate','Save practice pack (.osz)','download','dark'):btn('train','Build training map','audio-lines','dark','data-val="'+name+'"')}
 </section>`;
}
function overview(){
 if(!plays.length)return `<section class="card welcome">${art()}<h2>Find your next practice goal</h2><p>${db.autoSync?'Orbit checks for scores and replays from osu!lazer and stable while it’s open.':'Automatic sync is off. Enable it in Settings to keep your scores and replays up to date.'} Your history stays on this device.</p><div class="row">${db.hosted&&!db.connected?btn('hosted','Connect osu!','link','primary'):''}${btn('nav','Game folders','settings-2',db.hosted&&!db.connected?'secondary':'primary','data-val="settings"')}</div></section><section class="card pad"><h2>Try a practice map</h2><p>You can generate a local map with a tempo and skill of your choice before importing your first score.</p>${btn('nav','Open training studio','crosshair','secondary','data-val="training"')}</section>`;
 const acc=range.map(p=>p.accuracy),miss=range.map(p=>p.misses),ur=range.map(p=>p.analysis?.ur).filter(x=>x!=null),combo=range.map(p=>p.combo);
 const count=range.filter(p=>measured(p)&&!assisted(p)).length;
 return `${account?profileStats():''}
 ${account&&db.replayStatus?.running?btn('nav','Analyzing public replays. View progress','cloud-download','plain more download-link','data-val="plays"'):''}
 <div class="stats">
  ${stat('Avg. accuracy',fmt(mean(acc),2),acc,'%')}
  ${stat('Avg. misses',fmt(mean(miss),1),miss)}
  ${stat('Best combo',fmt(combo.reduce((best,v)=>Math.max(best,v),0)),combo,'×')}
  ${stat('Unstable rate',fmt(mean(ur),1),ur)}
 </div>
 <div class="grid">
 <section class="card chart"><div class="spread row"><h2>Performance</h2>${choices('metric','Chart metric',['Accuracy','Misses','Combo','UR','pp',...(account?['Global rank','Total pp']:[])].map(x=>[x,x]),metric)}</div><div id="graph">${drawGraph()}</div></section>
 ${practiceCard()}
 <div class="level-slot">${levelPanel()}</div>
 <section class="recent card"><div class="row spread cardhead"><h2>Recent plays</h2>${btn('nav','View all plays','','plain more','data-val="plays"')}</div>${playsTable(range.slice(0,6),true)}</section>
 <section class="breakdown card"><div class="row spread"><h2>Skill breakdown</h2>${btn('helpSkills','','info','plain','aria-label="About these estimates"')}</div><p class="caption">300 window across ${fmt(count)} ${count===1?'replay':'replays'}</p>${skillList(skills)}<div class="footline">${btn('nav','Find practice maps','','plain more','data-val="maps"')}</div></section>
 </div>${repeatReview(range)}`;
}
function repeatReview(values,pin=null){
 const groups=new Map();
 for(const p of values){
   if(assisted(p)||p.custom)continue;
   const k=p.hash+'|'+modText(p);
   if(!groups.has(k))groups.set(k,[]);
   groups.get(k).push(p);
 }
 const items=pin?groups.get(pin.hash+'|'+modText(pin)):[...groups.values()].sort((a,b)=>b.length-a.length)[0];
 if(!items||items.length<2||pin?.custom)return '';
 const sample=items.slice(0,12),take=Math.floor(sample.length/2),latest=sample.slice(0,take),before=sample.slice(-take);
 const diff=mean(latest.map(x=>x.accuracy))-mean(before.map(x=>x.accuracy));
 const misses=mean(latest.map(x=>x.misses))-mean(before.map(x=>x.misses));
 const m=model(sample[0]),bias=mean(sample.map(p=>p.analysis?.bias).filter(x=>x!=null));
 const target=priorities(sample).focus;
 return `<section class="card pad repeat"><div class="spread row"><h2>Repeat attempts</h2><span class="tag">${sample.length} plays · ${esc(modText(sample[0]))}</span></div>
 <div class="row repeat-body">${song(m)}<div class="clip"><small>Accuracy change</small><b>${diff>0?'+':''}${fmt(diff,2)} pts</b></div><div class="clip"><small>Misses per play</small><b>${misses>0?'+':''}${fmt(misses,1)}</b></div><div class="clip"><small>Mean timing</small><b>${bias===null?'—':fmt(Math.abs(bias),1)+' ms '+(bias<0?'early':'late')}</b></div>
 ${btn('repeat','Train '+target.skill.toLowerCase(),'crosshair','secondary','data-val="'+sample[0].key+'"')}</div>
 <p class="caption">Changes compare the latest ${take} with the first ${take} of these attempts. ${target.notes?fmt(target.clean)+' of '+fmt(target.notes)+' '+patternText[target.skill]+' were inside the 300 window.':'Add replays for input details.'}</p></section>`;
}
function profileStats(){
 return `<section class="account" aria-label="osu! profile">
   <strong>${esc(account.username)}</strong><span><b>${fmt(account.pp,1)}</b> pp</span>
   <span>Global <b>${account.globalRank?'#'+fmt(account.globalRank):'—'}</b></span>
   <span>${esc(account.country)} <b>${account.countryRank?'#'+fmt(account.countryRank):'—'}</b></span>
   <span><b>${pct(account.accuracy)}</b> overall</span><span><b>${fmt(account.playCount)}</b> plays</span></section>`;
}
function drawGraph(){
 const hist=metric==='Global rank',accuracy=metric==='Accuracy';
 const byPlay=!hist&&metric!=='Total pp';
 graph=hist?account.rankHistory.map((v,i)=>({v:v||null,label:'Day '+(i+1)})):metric==='Total pp'?db.history.map(h=>({v:h.pp,label:shortDate(h.date)})):range.slice().reverse().map((p,i)=>({v:({Accuracy:p.accuracy,Misses:p.misses,Combo:p.combo,UR:p.analysis?.ur,pp:p.pp})[metric],label:shortDate(p.date),p,attempt:i+1}));
 graph=graph.filter(x=>Number.isFinite(x.v));
 if(!graph.length)return '<div class="empty"><p>'+(metric==='pp'?'Sync an account to see pp for eligible scores.':'No measurements yet for this selection.')+'</p></div>';
 const a=graph.map(x=>x.v),min=a.reduce((x,y)=>Math.min(x,y)),max=a.reduce((x,y)=>Math.max(x,y));
 const step=Math.max(1,Math.ceil((Math.ceil(max)-Math.floor(min))/4));
 let low=Math.max(hist?1:0,Math.floor(min)-(min===max?2:0));
 if(accuracy)low=Math.min(low,100-4*step);
 const high=low+4*step;
 const {pts,d}=pathLine(a,700,168,0,hist?high:low,hist?low:high);
 const ix=pts.length-1;
 const labels=[...new Set(Array.from({length:Math.min(byPlay?5:4,graph.length)},(_,i)=>Math.round(i*ix/Math.max(1,Math.min(byPlay?4:3,ix)))))];
 const ticks=Array.from({length:5},(_,i)=>fmt(hist?low+i*step:high-i*step)+(accuracy?'%':''));
 const description=byPlay?'Play number, oldest first'+(graph.length<range.length?' ('+fmt(graph.length)+' measured)':''):hist?'Daily global rank':'Profile sync date';
 graph.forEach((entry,i)=>{entry.point=pts[i];entry.value=accuracy?pct(entry.v):fmt(entry.v,metric==='UR'||metric.endsWith('pp')?1:0)});
 return `<div class="plot" style="--scale:${Math.max(...ticks.map(t=>t.length))}ch" tabindex="0" role="group" aria-label="${metric} history. ${description}. Latest value ${graph[ix].value}. Use arrow keys to inspect values.">
 ${ticks.map((v,i)=>`<div class="tick" style="top:${i*25}%"><span>${v}</span></div>`).join('')}
 <svg viewBox="0 0 700 168" preserveAspectRatio="none" aria-hidden="true">${ix?`<defs><linearGradient id="volume" x1="0%" y1="0%" x2="0%" y2="100%"><stop stop-color="#b446ff" stop-opacity=".68"/><stop offset="1" stop-color="#7b1dcd" stop-opacity=".04"/></linearGradient></defs><path d="${d} L700 168 H0 Z" fill="url(#volume)"/><path class="trace" d="${d}" stroke="currentColor" stroke-width="2.3" vector-effect="non-scaling-stroke" stroke-linejoin="round" stroke-linecap="round" fill="none"/>`:''}</svg>
 <div id="spot" style="left:${pts[ix][0]/7}%;top:${pts[ix][1]/1.68}%"></div><output id="tip" aria-live="polite" hidden></output>
 <div class="labels">${labels.map(i=>`<span style="left:${pts[i][0]/7}%">${byPlay?'#'+graph[i].attempt:graph[i].label}</span>`).join('')}</div></div>
 <div class="chart-caption">${description}</div>`;
}
function attachGraph(){
 const area=$('.plot');if(!area)return;
 const tip=$('#tip'),spot=$('#spot'),start=spot.style.cssText,len=graph.length;
 let cursor=len-1;
 function show(i){
    cursor=clamp(i,0,len-1);
    const {point,p,attempt,label,value}=graph[cursor];
    const x=point[0]/7,y=point[1]/1.68;
    spot.style.left=x+'%';spot.style.top=y+'%';
    tip.textContent=(p?'Play '+attempt+', '+model(p).title+' ('+label+')':label)+' — '+value;
    tip.hidden=false;
    const margin=tip.offsetWidth/2;
    tip.style.left=clamp(x*area.clientWidth/100,margin,area.clientWidth-margin)+'px';
    tip.style.top=clamp(y*area.clientHeight/100+(y>50?-tip.offsetHeight-10:10),0,Math.max(0,area.clientHeight-tip.offsetHeight))+'px';
 }
 function hide(){tip.hidden=true;spot.style.cssText=start}
 area.onpointermove=e=>show(Math.round((e.clientX-area.getBoundingClientRect().left)/area.clientWidth*(len-1)));
 area.onpointerleave=()=>{if(document.activeElement!==area)hide()};
 area.onblur=hide;
 area.onfocus=()=>show(cursor);
 area.onkeydown=e=>{
   if(e.key==='Escape'){hide();return}
   const next={ArrowRight:cursor+1,ArrowLeft:cursor-1,Home:0,End:len-1}[e.key];
   if(Number.isInteger(next)){e.preventDefault();show(next)}
 };
}

function searchField(placeholder){return `<label class="search">${ico('search',17)}<input type="search" id="search" aria-label="${placeholder}" value="${esc(search)}" placeholder="${placeholder}"></label>`}
function replayLab(){
 const p=selected();
 if(!p)return `<div id="download-status">${replayActions()}</div><div id="replay-filters" class="row spread filters">${searchField('Search songs, artists or difficulties')}${choices('filter','Filter plays',[['all','All plays'],['local','Analyzed'],['public','Public replays'],['watch','Ready to watch'],['pending','Score only'],['failed','Failed plays'],['practice','Orbit training']],filter)}</div><section class="card" id="results">${playResults()}</section>`;
 const m=model(p);
 return `<div class="row spread filters">${btn('back','All replays','arrow-left','plain more')}<span>${esc(full(p.date))} · ${esc(p.source)}</span></div>
 <section class="card pad"><div class="row spread songhead">${song(m,esc(m.artist+' · '+m.version+' · '+modText(p)))}${grade(p)}</div>
 <div class="numbers">${[['Accuracy',pct(p.accuracy)],['Combo',fmt(p.combo)+'×'],['Misses',p.misses],['300 / 100 / 50',[p.great,p.ok,p.meh].map(n=>fmt(n)).join(' / ')],['Performance',fmt(p.pp,1)+(p.pp!=null?' pp':'')]].map(k=>'<div><small>'+k[0]+'</small><b>'+k[1]+'</b></div>').join('')}</div>
 </section><div id="replay-body">${p.analysis?'<p>Reading replay frames…</p>':pendingPlay(p)}</div>${repeatReview(plays,p)}`;
}
function playResults(){
 const filtered=plays.filter(p=>matches(model(p))&&({all:true,local:!!p.analysis,public:p.onlineReplay,watch:!!p.analysis&&canWatch(p),pending:!p.analysis,failed:!p.passed,practice:model(p).creator==='Orbit'})[filter]);
 return playsTable(filtered.slice(0,viewLimit))+more(filtered.length);
}
function pendingPlay(p){
 const online=canFetch(p);
 return empty(p.hasFile?'Score saved':'No local replay',esc(p.issue||(online?p.hasFile?'Get the matching chart from osu! to analyze this replay.':'This replay is available through your connected osu! account.':'Import the .osr and matching .osu or .osz to inspect the cursor and timing.')),`${online?btn('fetch',p.hasFile?'Get chart':'Get public replay','cloud-download','primary','data-val="'+p.key+'"'):''}${btn('import','Import files','upload','secondary')}`);
}
async function openReplay(p,playback){
 if(!p?.analysis)return;
 if(!playback&&!canWatch(p)){$('#replay-body').innerHTML=replaySummary(p);return}
 try{
 const data=playback||await request('play/'+p.key);
 if(p.key!==detail||!$('#replay-body'))return;
 const {stats,hits,frames,radius}=data,at=stats.worst;
 const start=Math.max(0,hits[0].t-1200),end=hits.reduce((n,h)=>Math.max(n,h.riskTime||0),hits.at(-1).t)+500;
 const group=replayFocus(p)?.skill||Object.entries(stats.bySkill).sort((a,b)=>(b[1].notes-b[1].clean)-(a[1].notes-a[1].clean))[0][0];
 const bias=stats.bias;
 const errors=hits.filter(h=>h.offset!=null);
 const bands=Array.from({length:31},()=>0);
 errors.forEach(h=>bands[clamp(Math.round(h.offset/10)+15,0,30)]++);
 const filters=reviewFilters(hits);
 $('#replay-body').innerHTML=`<div class="grid detail">
 <section class="card pad playfield"><div class="row spread"><h2>Cursor review</h2>${choices('speed','Playback speed',[[.25,'0.25×'],[.5,'0.5×'],[1,'1×']],1)}</div>
 <canvas aria-label="Replay cursor and estimated targets" width="1024" height="768" id="field"></canvas>
 <div class="row controls">${btn('play','','play','primary','id="play" aria-label="Play or pause"')}<input type="range" min="${start}" max="${end}" id="scrub" aria-label="Replay position" value="${at}"><output id="timer"></output></div>
 <div class="row spread controls"><span id="event"></span>${btn('worst','Review '+sec(at),'focus','secondary small')}</div>
 <p class="caption" id="trace-caption"></p>
 <p class="caption">Map clock · Press timing uses real milliseconds. Stacking is estimated. Slider paths and spinners are omitted.</p>
 </section>
 <section class="card pad inspector"><div class="row spread"><h2>Hit review</h2>${choices('note-filter','Which objects to review',filters,filters[0][0])}</div>
 <div class="note-nav">${btn('prev-note','','arrow-left','secondary','id="note-prev" aria-label="Previous object"')}${choices('note-picker','Select a replay object',[],0)}${btn('next-note','','arrow-right','secondary','id="note-next" aria-label="Next object"')}</div>
 <div id="selected-note"></div>
 <label class="local-toggle"><input type="checkbox" id="note-loop">Loop this passage</label>
 <small>${stats.hitCountsMatch===false?'Hit totals differ from osu! — review these estimates with care.':'Estimated from cursor and key frames. Aim distances use osu! pixels.'}</small></section>
 ${movementSummary(hits)}
 <section class="card pad diagnosis">
 <h2>Timing distribution</h2><div class="numbers"><div><small>Mean offset</small><b>${bias>0?'+':''}${fmt(bias,1)} ms</b></div><div><small>Unstable rate</small><b>${fmt(stats.ur,1)}</b></div><div><small>Great window</small><b>±${fmt(stats.window,1)} ms</b></div></div>
 <div class="hist">${bands.map((n,i)=>`<i title="${(i-15)*10} ms · ${n} presses" class="${Math.abs((i-15)*10)<=stats.window?'great':''}" style="height:${n/Math.max(1,...bands)*100}%"></i>`).join('')}</div><div class="row spread caption"><span>Early</span><span>0 ms</span><span>Late</span></div>
 <p class="caption">${fmt(stats.matched)} of ${fmt(stats.considered)} targets matched. ${stats.drift==null?'':'Average absolute timing error '+(stats.drift===0?'was unchanged':(stats.drift>0?'rose':'fell')+' by '+fmt(Math.abs(stats.drift),1)+' ms')+' from the first third to the last.'}</p>
 <div class="passage"><div><b>${sec(at)} – ${sec(at+10000)}</b><small>${fmt(stats.drops)} practice notes in this section</small></div>
 ${btn('train','Train '+group.toLowerCase(),'crosshair','secondary','data-val="'+group+'" data-play="'+p.key+'"')}</div></section>
 ${reviewSummary(p,stats,hits)}</div>
 <section class="card pad"><h2>Pattern estimates</h2>${skillList(skillProfile([p]),group)}</section>`;
 const ctx=$('#field').getContext('2d'),slider=$('#scrub');
 const style=getComputedStyle(document.documentElement),token=name=>style.getPropertyValue('--'+name).trim();
 const palette=Object.fromEntries(['lime','danger','teal','ink','trail','white','body'].map(name=>[name,token(name)]));
 ctx.scale(2,2);
 function index(list,t){let lo=0,hi=list.length;while(lo<hi){const mid=(lo+hi)>>1;if(list[mid].t<=t)lo=mid+1;else hi=mid}return lo}
 const circle=(x,y,r,color,fill=false)=>{ctx.beginPath();ctx.arc(x,y,r,0,Math.PI*2);ctx.strokeStyle=ctx.fillStyle=color;fill?ctx.fill():ctx.stroke()};
 function draw(){
   const t=+slider.value,i=index(frames,t)-1,hi=index(hits,t+850),lo=index(hits,t-200);
   ctx.clearRect(0,0,512,384);ctx.lineWidth=2;
   let recent;
   for(let j=hi-1;j>=lo;j--){
     const h=hits[j],gap=h.t-t;
     const color=gap<0?h.outcome==='Clean'?palette.lime:palette.danger:h.type===2?palette.teal:palette.ink;
     ctx.globalAlpha=clamp((850-gap)/200,.1,.95);
     circle(h.x,h.y,radius,color+'33',true);circle(h.x,h.y,radius,color);
     if(gap>0)circle(h.x,h.y,radius*(1+gap/400),color);
     ctx.textAlign='center';ctx.fillStyle=color;ctx.font='700 14px '+palette.body;ctx.fillText(h.type===2?'S':j+1,h.x,h.y+5);
     if(gap<=0&&!recent)recent=h;
   }
   ctx.globalAlpha=1;
   const target=currentReview?.index,h=hits[target],prior=hits[target-1];
   if(h&&Math.abs(t-h.t)<Math.max(230*p.rate,h.gap||0)){
     if(h.motion?.pathPx!=null&&prior){
       const a=prior.t+prior.offset*p.rate,b=h.t+h.tap*p.rate;
       const left=index(frames,a-.00001),right=index(frames,b+.00001);
       ctx.save();ctx.lineWidth=1.5;ctx.strokeStyle='#d0c6ef';ctx.setLineDash([4,5]);
       ctx.beginPath();ctx.moveTo(prior.x,prior.y);ctx.lineTo(h.x,h.y);ctx.stroke();
       ctx.strokeStyle=palette.teal;ctx.lineWidth=2.6;ctx.setLineDash([]);ctx.beginPath();
       for(let j=left;j<right&&j<left+2048;j++)ctx.lineTo(frames[j].x,frames[j].y);
       ctx.stroke();circle(h.x+h.dx,h.y+h.dy,5,palette.teal,true);ctx.restore();
     }
     if(h.input?.extraX!=null)circle(h.input.extraX,h.input.extraY,13,'#ffbc62');
   }
   for(let j=Math.max(0,i-12);j<=i;j++){const f=frames[j];circle(f.x,f.y,Math.max(1,6-(i-j)*.45),palette.trail,true)}
   if(i>=0){const f=frames[i];circle(f.x,f.y,f.keys?9:6,palette.lime,true);circle(f.x,f.y,10,palette.white)}
   $('#timer').value=stamp(t)+' / '+sec(end);
   const atTap=h&&Math.abs(t-(h.t+(h.tap||0)*p.rate))<=1;
   const last=atTap?h:recent||hits[index(hits,t)-1];
   $('#event').textContent=last?last.kind+' · '+last.outcome+(last.tap==null?'':' · '+fmt(last.tap,1)+' ms'):'Lead-in';
 }
 let playing=false,prev,loopStart=start,loopEnd=end;
 const loop=$('#note-loop');
 function pause(){playing=false;cancelAnimationFrame(animation);$('#play').innerHTML=ico('play')}
 function frame(now){
   if(!slider.isConnected)return;
   slider.value=+slider.value+(now-prev)*Number($('#speed').value)*p.rate;prev=now;
   if(loop.checked&&+slider.value>=loopEnd)slider.value=loopStart;
   draw();
   if(!loop.checked)review.track(+slider.value);
   if(+slider.value>=end)pause();else animation=requestAnimationFrame(frame)
 }
 function play(){
   if(playing)return pause();
   if(loop.checked)slider.value=loopStart;
   else if(+slider.value>=end)slider.value=start;
   playing=true;prev=performance.now();$('#play').innerHTML=ico('pause');animation=requestAnimationFrame(frame)
 }
 $('#play').onclick=play;
 const review=setupReview(p,data,(_,time,hit)=>{
   pause();
   loopStart=Math.max(start,hit.t-1400);loopEnd=Math.min(end,time+1000);
   slider.value=time;draw();
   if(loop.checked)play();
 });
 loop.onchange=()=>{if(loop.checked&&!playing)play()};
 $('[data-do="worst"]').onclick=()=>{pause();loop.checked=false;slider.value=Math.max(start,at-900);draw();play()};
 slider.oninput=()=>{pause();loop.checked=false;draw();review.track(+slider.value)};
 }catch(e){if(p.key===detail&&$('#replay-body'))$('#replay-body').innerHTML='<p class="note">'+esc(e.message)+'</p>'+replaySummary(p)}
}
function matches(m){return [m.title,m.artist,m.version,m.creator].join(' ').toLowerCase().includes(search.trim().toLowerCase())}
function more(n){return n>viewLimit?'<div class="center row bottom">'+btn('more','Show more · '+fmt(n-viewLimit)+' left','chevron-down','secondary')+'</div>':''}
let skillCursor=null,skillTotal=0,skillStars='auto',skillTerm='',catalogKey='',skillMessage='',skillRequest=0;
function beatmaps(){
 const header=[['suggested','For you'],['practice','Replay practice'],['ranked','Best rated'],['all','Library'],['mastered','Mastery'],['most','Most played']];
 const level=levels();
 const ranked=mode==='ranked';
 const bar=ranked?`<form id="skill-search" class="row filters">
    <label class="search">${ico('search',17)}<input id="skill-query" type="search" maxlength="120" value="${esc(skillTerm)}" aria-label="Search ranked sets" placeholder="Artist, song or mapper"></label>
    ${choices('skill-stars','Difficulty',[['auto',level.orbit?'Orbit · '+fmt(level.orbit,2)+' ★':'Near my level'],...(level.official?[['osu','osu! · '+fmt(level.official,2)+' ★']]:[]),['0','Any difficulty'],...Array.from({length:11},(_,i)=>[String(i+1),'Around '+(i+1)+' ★'])],skillStars)}
    ${btn('online','Search osu!','cloud-download','secondary')}</form>`:
    mode==='suggested'?'':`<div class="row filters">${searchField('Find a beatmap')}${mode==='most'?btn('online','Get my maps','cloud-download','secondary'):''}</div>`;
 return `<div class="row spread filters"><div class="tabs">${header.map(([v,t])=>tab('mapmode',v,t,v===mode)).join('')}</div>${choices('skill','Focus skill',skillNames.map(x=>[x,x]),skill)}</div>
 ${mode==='suggested'?levelPanel():''}${bar}<div id="results">${mapsList()}</div>`;
}
function skillQuery(){
 const l=levels(),level=l.orbit||l.official||targets(plays,db.maps,skill).stars;
 const stars=mode!=='ranked'||skillStars==='auto'?level:skillStars==='osu'?l.official||level:Number(skillStars);
 const query=mode==='ranked'?skillTerm:'';
 return {stars,query,focus:skill,sort:'rating'};
}
function catalogMode(){return mode==='ranked'||mode==='suggested'}
async function loadSkillCatalog(append=false,force=false){
 if(page!=='maps'||!catalogMode()||!db.connected)return;
 const params=skillQuery(),key=JSON.stringify(params);
 if(!append&&!force&&catalogKey===key)return;
 const marker=++skillRequest;
 if(!append){online=[];skillCursor=null;skillTotal=0;catalogKey=key}
 skillMessage='Looking up ranked '+skill.toLowerCase()+' maps on osu!…';
 $('#results').innerHTML=mapsList();
 const active=()=>marker===skillRequest&&page==='maps'&&catalogMode()&&catalogKey===key;
 try{
    const cursor=append?skillCursor:null;
    const res=await request('catalog',{...params,cursor});
    if(!active())return;
    const seen=new Set(online.map(m=>m.id));
    for(const m of res.maps)if(!seen.has(m.id)){online.push(m);seen.add(m.id)}
    skillTotal=res.total;
    skillCursor=res.cursor&&res.cursor!==cursor?res.cursor:null;
    skillMessage='';
 }catch(e){if(!active())return;skillMessage=e.message;catalogKey=''}
 if(active()||marker===skillRequest&&page==='maps'&&catalogMode())$('#results').innerHTML=mapsList();
}
function beatmapCard(row){
 const {m,count,played,last,errors,notes,attempts}=row;
 const status=mastery[m.hash],master=status?.mastered;
 const description=last?
   (notes?fmt(errors)+' of '+fmt(notes)+' '+patternText[skill]+' outside the clean window':'Last attempt · '+pct(last.accuracy)+' · '+fmt(last.misses)+' misses')+' · '+fmt(attempts)+' recent '+(attempts===1?'try':'tries'):
   m.searchTag?(m.rating>0?'Set rating '+fmt(m.rating,2)+'/10':'Ranked by set rating')+(m.favourites?' · '+fmt(m.favourites)+' favorites':'')+' · '+esc(m.searchTag):
   master?'<strong>Mastered · '+esc(modText(status.p))+' → '+status.suggestion[0]+'</strong> '+status.suggestion[1]:
   status?.good?'One qualifying play. Repeat at ≥98% accuracy to check consistency.':
   mode==='most'?'Mapped by '+esc(m.creator):(count?fmt(count)+' '+patternText[skill]+' · ':'')+(played?'Previously played':'Unplayed')+' · '+esc(m.source);
 const replay=last||status?.p;
 return `<article class="card map"><div class="row spread">${song(m)}<b class="star">${m.stars?fmt(m.stars,2)+' ★':'— ★'}</b></div>
  <div class="row meta"><span>${fmt(m.bpm)} BPM</span><span>AR ${fmt(m.ar,1)}</span><span>OD ${fmt(m.od,1)}</span><span>${m.length?sec(m.length*1000):'—'}</span></div>
  <p>${description}</p>
  <div class="row spread">${m.id>0?link('https://osu.ppy.sh/beatmaps/'+Number(m.id),'Open beatmap'):'<span>Local difficulty</span>'}
  ${replay&&mode!=='most'?btn('replay','Review play','play','secondary small','data-val="'+esc(replay.key)+'"'):db.connected&&m.id>0?btn('history','Get scores','cloud-download','secondary small','data-val="'+Number(m.id)+'"'):''}</div></article>`;
}
function mapGrid(rows){return '<section class="mapgrid">'+rows.map(beatmapCard).join('')+'</section>'}
function mapsList(){
 const {stars,bpm,candidates,picks,repeats}=recommend(plays,db.maps,skill,mastery,levels().orbit||levels().official);
 const connect=empty('Explore ranked beatmaps','Connect to search osu! for '+patternText[skill]+' and review your older plays.',btn('hosted','Connect osu!','link','primary'));
 const heading=(title,val)=>'<div class="row spread sectionTitle"><h2>'+title+'</h2>'+btn('mapmode','See all','chevron-right','plain more','data-val="'+val+'"')+'</div>';
 const onlinePicks=()=> {
    if(!db.connected)return connect;
    const recommendations=ratedForSkill(online,skillQuery().stars||stars,bpm,mastery,mode==='suggested');
    const compact=mode==='suggested';
    const subtitle=compact?'Highly rated sets near '+fmt(stars,2)+' ★, ordered by difficulty and pace.':'osu! sets sorted by community rating. Each set shows the difficulty closest to your level.';
    const moreCatalog=skillCursor&&!compact?'<div class="row bottom center">'+btn('catalog-more','Load more sets','chevron-down','secondary')+'</div>':'';
    return '<p class="caption intro">'+subtitle+' The '+esc(tags[skill])+' tag applies to the set.'+(skillTotal?' '+fmt(skillTotal)+' sets matched.':'')+'</p>'+
      (recommendations.length?mapGrid(recommendations.slice(0,compact?4:viewLimit))+(compact?'':more(recommendations.length)):'')+
      (skillMessage?'<p role="status" class="note">'+esc(skillMessage)+(catalogKey?'':btn('online','Retry','refresh-cw','secondary small'))+'</p>':
      (!recommendations.length?empty('No tagged charts in this range','Try another difficulty, search term or skill.',compact?btn('mapmode','Best rated','trending-up','secondary','data-val="ranked"'):''):'')+
      (!compact&&recommendations.length<=viewLimit?moreCatalog:''));
 };
 if(mode==='ranked')return onlinePicks();
 if(mode==='suggested'){
    return heading(skill+' on osu!','ranked')+onlinePicks()+
      (repeats.length?heading('Worth replaying','practice')+mapGrid(repeats.slice(0,4)):'')+
      (picks.length?heading('From your library','all')+mapGrid(picks.filter(x=>!x.played).concat(picks.filter(x=>x.played&&!repeats.some(r=>r.m.hash===x.m.hash))).slice(0,4)):'')+
      (!picks.length&&!repeats.length?empty('Build a '+skill.toLowerCase()+' drill','Train this skill with patterns and a tempo based on your history.',btn('train','Create drill','crosshair','primary','data-val="'+skill+'"')):'');
 }
 if(mode==='most'&&!db.connected)return connect;
 const cards=(mode==='practice'?repeats:mode==='most'?online.map(m=>({m})):candidates.filter(x=>mode!=='all'||x.m.source!=='Online')).filter(({m})=>matches(m)&&(mode!=='mastered'||mastery[m.hash]?.good>0));
 const intro=mode==='mastered'?'Two of your last five attempts on the same difficulty, mods and rate must reach 98% with zero misses and full combo when known. Custom settings and assisted plays are excluded. This is a coaching rule.':mode==='most'?'Choose a difficulty to look up retained scores for your account, including older public replays.':mode==='practice'?'Local maps you’ve already played, prioritizing errors on '+patternText[skill]+' across your last five attempts per map. Mastered difficulties are excluded.':'Beatmaps scanned from your games or added as files.';
 const blank=mode==='mastered'?'Aim for a clean 98% pass on a familiar difficulty.':mode==='practice'?'Sync a few plays with '+patternText[skill]+' or try another skill.':mode==='most'?'Choose Get my maps to fetch your play history.':'Try another search or import some maps.';
 return '<p class="caption intro">'+intro+'</p>'+(cards.length?mapGrid(cards.slice(0,viewLimit))+more(cards.length):empty('No matching maps',blank))+
   (mode==='most'&&db.connected?'<div class="row center bottom">'+(mostPage?btn('mostprev','Previous','arrow-left','secondary'):'')+' Page '+(mostPage+1)+btn('mostnext','Next','arrow-right','secondary')+'</div>':'');
}
function training(){
 const evidence=practiceGroup||(detail?[selected()]:plays);
 drill=drill||targets(evidence,db.maps,skill);
 const r=(id,name,min,max,step=1)=>`<div class="control"><div class="row spread"><label for="d-${id}">${name}</label><output for="d-${id}" id="v-${id}">${drill[id]}</output></div><input id="d-${id}" type="range" min="${min}" max="${max}" step="${step}" value="${drill[id]}"></div>`;
 return `<div class="grid studio"><section class="card pad"><div class="row spread"><h2>Practice settings</h2>${btn('reset','Reset','rotate-ccw','plain more')}</div>
 <div class="chips">${skillNames.map(s=>tab('choose',s,ico(icons[s])+s,s===skill)).join('')}</div>
 <p>${drill.reason?esc(drill.reason):drill.evidence?'Based on '+drill.evidence+' relevant '+(drill.evidence===1?'replay':'replays')+' at about '+drill.base+' BPM. Starting at '+Math.round(drill.factor*100)+'% of that tempo.':'Starting with '+(plays.length?'your recent map settings':'a beginner preset')+'. Adjust the tempo to a comfortable pace.'}</p>
  ${skill==='Rhythm'?choices('pulse','Rhythm style',[['pulse','Single taps and pairs'],['mixed','Syncopated rhythms']],drill.pulse?'pulse':'mixed'):''}
 ${r('bpm','Tempo (BPM)',70,240)}${skill==='Jumps'?r('spacing','Jump spacing (px)',90,280):''}
 ${r('ar','Approach rate',1,10,.5)}${r('od','Overall difficulty',1,10,.5)}${r('cs','Circle size',2,7,.5)}
 <div class="row spread"><strong>Length</strong>${choices('bars','Drill length',[8,16,24,32].map(n=>[n,n+' bars']),drill.bars)}</div>
 </section><section>${practiceCard(true)}
 <article class="card pad practice-notes"><h2>How to practice</h2><p>${esc(drill.cue||advice[skill])}</p><p id="studio-plan"></p>
 <div class="drill-goal"><strong>${ico('target')} Practice goal</strong><p>After Warmup, aim for two no-mod clears of Focus at ${fmt(drill.goal||90)}% or higher. Then try Push.</p></div>
 <p class="caption">Open the pack in stable or lazer. All three difficulties are unranked and include a two-bar count-in.</p></article></section></div>`;
}
function updateStudio(){
 for(const key of ['bpm','ar','od','cs','spacing']){const el=$('#d-'+key);if(el){drill[key]=+el.value;$('#v-'+key).value=el.value}}
 drill.bars=+$('#bars').value;$('#studio-summary').textContent=drill.bars+' bars at '+drill.bpm+' BPM.\n'+Math.round((drill.bars+2)*240/drill.bpm)+' seconds including the count-in.';
 const plan=drillPlan(drill);$('#studio-plan').textContent=plan;$('#studio-plan').hidden=!plan;
}

function sourceSummary(){
 return (db.lazer&&db.stable?'lazer + stable':db.lazer?'osu!lazer':db.stable?'osu!stable':db.connected?'osu! account':'Local files')+'<br>'+fmt(plays.length)+' plays';
}
function folderRow(client){
 const name='osu!'+client,pin=db[client+'Override'],path=db[client];
 const mode=pin?(path?'Custom':'Unavailable'):(path?'Detected':'Automatic');
 return `<div class="folder-row">
  <div><strong>${name}</strong><span>${mode}</span>
   <p dir="auto">${esc(pin||path||(client==='lazer'?'Choose a data folder containing client.realm.':'Choose a game folder containing Songs or scores.db.'))}</p>
  </div>
  <div class="row">${pin?btn('unpin','Use automatic','','plain more','data-val="'+client+'" aria-label="Use automatic detection for '+name+'"'):''}
  ${btn('browse','Browse','folder-open','secondary small','data-val="'+client+'" aria-label="Choose '+name+' folder"')}</div>
 </div>`;
}
function syncMessage(){
 if(db.syncStatus?.message)return db.syncStatus.message;
 if(db.autoSync===false)return 'Automatic sync is off. Select Sync now to check both clients.';
 if(!db.lastScan)return 'Checking this PC for osu!…';
 if(!db.lazer&&!db.stable)return 'No local game found.'+(db.connected?' Checking your osu! account.':' Open osu! or choose a folder.');
 return 'Last local check '+full(db.lastScan)+' · '+fmt(db.plays.length)+' scores · '+fmt(db.plays.filter(p=>p.hasFile).length)+' replay files';
}
function accountLine(){
 return db.player?'Signed in as <b>'+esc(db.player.username)+'</b>. Last account sync '+esc(full(db.lastSync))+'.':db.autoSync?'Waiting for your first score update.':'Select Sync now to load your account.';
}
function settings(){
 return `<div class="settings"><section class="card pad"><div class="row spread"><h2>osu! account</h2><span class="tag">${db.connected?'Connected':'Offline'}</span></div>
 ${db.connected?`<p id="account-line">${accountLine()}</p><div class="row">${btn('disconnect','Disconnect','log-out','secondary')}</div>`:
 `<p>Connect to see global and country rank, pp, recent attempts, best scores and public replays from stable and lazer.</p>
 ${db.hosted?btn('hosted','Connect osu!','link','primary'):'<p class="note">Online sign-in is unavailable in this build.</p>'}
 <p class="caption">Approve access on osu.ppy.sh. Orbit remembers your connection on this PC.</p>`}
 <p class="caption">Sync checks up to 100 recent plays and 200 top scores. For older scores, open Beatmaps → Most played. Only replays osu! makes available can be downloaded.</p>
 </section>
 <section class="card pad" id="game-folders"><div class="row spread"><h2>Game folders</h2>
 <label class="local-toggle"><input type="checkbox" id="auto-sync" ${db.autoSync!==false?'checked':''}>Automatic sync</label></div>
 <p>While Orbit is open, it checks local scores and replays first. With a connected account, it checks osu! every two minutes for missing plays and available replays.</p>
 <div id="folder-paths">${folderRow('lazer')}${folderRow('stable')}</div>
 <p class="caption" role="status" id="sync-status">${esc(syncMessage())}</p></section>
 ${replaySettings()}
 ${db.updates?'<section class="card pad" id="app-updates" data-update="'+esc(JSON.stringify(db.updates))+'">'+updatePanel(db.updates)+'</section>':''}
 <section class="card pad"><h2>Local data</h2><p>Orbit saves your scores, charts, replay files and estimates under <code>%LOCALAPPDATA%\\Orbit\\profile</code>. A sync keeps older plays. Account credentials are encrypted for this Windows user. The local library is readable by anyone with access to your Windows profile.</p><p>Disconnecting removes the login. Clear history also deletes your local Orbit data and settings. Your osu! files are untouched.</p><div class="row">${btn('clear','Clear history','trash-2','secondary danger')}${btn('quit','Quit Orbit','log-out','secondary')}</div></section></div>`;
}
function guide(){
 return `<div class="settings"><section class="card pad"><h2>Make one change per session</h2><p>Pick a skill with recurring errors, inspect the hardest section, then build a drill. Hold the spacing constant as you raise the tempo. Check your progress on an unfamiliar map before returning to your benchmark.</p>${btn('nav','Start training','crosshair','primary','data-val="training"')}</section>
 <section class="card pad"><h2>Reading the data</h2>
 <p><b>Accuracy</b> measures judgement value. Lazer can include slider components. <b>Grade</b> is a letter for one score. A standard lazer S usually needs 95% accuracy with no misses. Stable checks 300s, 50s and misses instead.</p>
 <p><b>Global rank</b> is your position by total performance points in your ruleset. Smaller is higher. <b>pp</b> reflects how difficult a score was. Top plays contribute a decreasing share to your total. A new play’s pp is rarely the amount you gain.</p>
 <p><b>Unstable rate</b> here is 10 times the population standard deviation of matched tap offsets, in real-time milliseconds. Lower means tighter timing. The mean tells you early (negative) or late (positive).</p>
 <p><b>Mastery</b> is Orbit’s suggestion threshold. It takes two 98%+ passes with no misses in five attempts on the same difficulty and settings, with max combo when known. Hidden tests reading, Hard Rock tests precision, and Double Time raises the pace by 50% by default. Custom rates may be unranked.</p>
 <p>${link('https://osu.ppy.sh/wiki/en/Performance_points','Performance points')} · ${link('https://osu.ppy.sh/wiki/en/Gameplay/Grade','Grades')} · ${link('https://osu.ppy.sh/wiki/en/Gameplay/Unstable_rate','Timing')}</p></section>
 <section class="card pad"><h2>How Orbit estimates skills</h2>${explain()}<p>Skills use matching input data. Official score stats appear separately. No model training or external AI service is used. The desktop library design was informed by ${link('https://github.com/DerTesti/fumen','fumen')}.</p></section></div>`;
}
function explain(){return `<p>Each row shows how often you pressed inside the circle and the Great (300) timing window. For sliders, a release across a tick or repeat also lowers this percentage. Exact timing is 0 ms. A dash means no sample. The saved osu! result takes priority over these estimates.</p>
<p>In Replay lab, check possible combo breaks or step through all objects. A 100 or 50 on a circle still keeps combo. Orbit looks for missed targets and unheld slider ticks or repeats. Choose Train this pattern to build a drill from the selected object.</p>
<p>Orbit looks for slider heads, jumps of at least 155 pixels within 560 ms, fast groups of 5–9 notes or streams of 10+ with gaps up to 156 ms (tempo adjusted on Orbit drills), and changes in rhythm. Timing covers other notes. Slider tails, ticks, stacking, note lock, spinners and unusual mods can make the replay differ from the result screen.</p>
<p>The suggested focus favors recurring errors across at least two plays and 24 targets, discounting small samples. With less data Orbit starts with your most common pattern.</p>`}
function importDialog(){popup('Import files',`<div class="drop">${ico('upload',28)}<b>Drop your files here</b><span>.osr replay, .osu beatmap or .osz pack</span>${btn('pick','Choose files','folder-open','primary')}</div><p>For a replay, include its original beatmap if it isn’t already in your library. Orbit matches files by checksum. Add up to 500 files and 120 MB at once.</p>${btn('scan','Scan installed games','folder-sync','secondary')}`)}
async function addFiles(files){
 if(!files.length)return;
 if(files.length>500||files.reduce((n,f)=>n+f.size,0)>120*1024*1024){modal.close();return notice('Choose at most 500 files totaling 120 MB.',true)}
 modal.close();
 await run('Analyzing imported files…',async()=>{
    const form=new FormData();for(const file of files)form.append('files',file);
    const r=await request('import',form);await load();notice('Read '+r.count+' files. '+(r.skipped?r.skipped+' skipped.':'Duplicates merged.'));
 });
}
async function startLogin(){
 modal.close();
 await run('Opening osu!…',async()=>{
    const result=await request('login',{});
    if(!result.desktop){location.assign(result.url);return}
    popup(result.opened?'Finish connecting on osu!':'Open the sign-in link',
      '<p>Approve Orbit on osu.ppy.sh in your browser. Keep Orbit running and your scores will appear here automatically.</p>'+
      '<details '+(result.opened?'':'open')+'><summary>Browser didn’t open?</summary><p>Open this link in a browser on this PC. Keep the link private.</p>'+
      '<label>Temporary sign-in link<input id="auth-url" readonly autocomplete="off"></label>'+
      btn('copy-login','Copy sign-in link','link','secondary')+'</details>');
    const field=$('#auth-url');
    field.value=result.url;
    const expiry=setTimeout(()=>{
      if(field.isConnected&&modal.open){modal.close();notice('Sign-in expired. Click Connect osu! to try again.')}
    },480000);
    modal.addEventListener('close',()=>{field.value='';clearTimeout(expiry)},{once:true});
 });
}
async function sync(action='sync',body={}){
 modal.close();await run('Scanning game folders…',async()=>{
 try{await request(action,body)}finally{await load()}
 if(action!=='folders')notice('Library updated · '+plays.length+' plays · '+plays.filter(measured).length+' analyzed')
 });
}
async function onlineSearch(){
 if(catalogMode()){
    skillTerm=$('#skill-query')?.value.trim()||'';viewLimit=25;
    if(!db.connected)return startLogin();
    return loadSkillCatalog(false,true);
 }
 await run('Checking osu!…',async()=>{
    if(!db.connected)throw new Error('Connect an osu! account in Settings first.');
    online=await request('most',{offset:mostPage*100});
    viewLimit=25;render();notice(online.length+' standard maps found.');
 })
}
function navigateDrill(kind,key){reset();page='training';skill=kind;detail=key||null;render();window.scrollTo(0,0);$('#content').focus({preventScroll:true})}
function closeMenu(restore=false){
 const toggle=$('#menu-toggle');
 if(toggle?.getAttribute('aria-expanded')!=='true')return;
 toggle.setAttribute('aria-expanded','false');
 if(restore)toggle.focus();
}
document.addEventListener('keydown',e=>{if(e.key==='Escape'&&!modal.open)closeMenu(true)});
document.addEventListener('focusin',e=>{if(!e.target.closest('aside'))closeMenu()});
document.addEventListener('click',async e=>{
 if(e.target.closest('#menu-toggle')){
    const toggle=$('#menu-toggle');
    toggle.setAttribute('aria-expanded',String(toggle.getAttribute('aria-expanded')!=='true'));
    return;
 }
 if(!e.target.closest('#destinations')||e.target.closest('button'))closeMenu(!!e.target.closest('#destinations'));
 const el=e.target.closest('[data-do]');if(!el||loading)return;
 const act=el.dataset.do,val=el.dataset.val;
 switch(act){
 case 'retry':location.reload();break;
 case 'close':modal.close();break;
 case 'nav':{
   const storage=!!el.closest('#download-status')&&val==='settings';
   go(val);
   if(storage){$('#replay-storage')?.scrollIntoView({block:'center'});$('#cache-limit')?.focus({preventScroll:true})}
   break;
 }
 case 'profile':popup('Player profile',`<p>Choose whose scores to analyze. Orbit keeps each player’s results separate.</p>${users.length?choices('person','Player',users.map(([id,x])=>[id,x.name+' · '+fmt(x.count)+' plays']),person):''}<p>${btn('nav',db.connected?'Manage account':'Connect osu!','link','primary','data-val="settings"')}</p>`);break;
 case 'update-check':await updateApp('update-check',{});break;
 case 'level-help':popup('Practice difficulty',levelHelp());break;
 case 'difficulty':{
    const chosen=skill||focus.skill;
    reset();page='maps';mode='ranked';skill=chosen;skillStars=val==='osu'?'osu':'auto';
    render();window.scrollTo(0,0);$('#skill-stars')?.focus({preventScroll:true});break;
 }
 case 'train-hit':{
    const p=selected(),hit=currentReview?.play===p?.key&&currentReview.hits[Number(val)];
    if(!hit||!p)break;
    reset();skill=hit.kind;detail=p.key;page='training';drill=drillFromHit(p,db.maps,hit);
    render();window.scrollTo(0,0);$('#content').focus({preventScroll:true});break;
 }
 case 'browse':case 'unpin':{
    try{
      const path=act==='browse'?(await request('browse',{client:val})).path:'';
      if(path==null)break;
      await sync('folders',{[val]:path});
      $('[data-do="browse"][data-val="'+val+'"]')?.focus({preventScroll:true});
    }catch(error){notice(error.message,true)}
    break;
 }
 case 'sync':case 'scan':await sync(act);break;
 case 'import':importDialog();break;
 case 'pick':$('#files').click();break;
 case 'repeat':{
    const p=plays.find(s=>s.key===val);
    const subset=(page==='overview'?range:plays).filter(s=>s.hash===p.hash&&modText(s)===modText(p)&&!s.custom&&!assisted(s)).slice(0,12);
    reset();practiceGroup=subset;skill=priorities(subset).focus.skill;page='training';render();window.scrollTo(0,0);break;
 }
 case 'train':modal.close();navigateDrill(val,el.dataset.play);break;
 case 'choose':case 'reset':drill=null;if(val)skill=val;render();$('.chips .active')?.focus({preventScroll:true});break;
 case 'more':viewLimit+=25;$('#results').innerHTML=page==='plays'?playResults():mapsList();break;
 case 'replay':page='plays';detail=val;render();window.scrollTo(0,0);break;
 case 'back':detail=null;render();break;
 case 'mapmode':skillRequest++;catalogKey='';skillMessage='';skillCursor=null;skillTotal=0;skillTerm='';mode=val;mostPage=0;online=[];search='';viewLimit=25;render();$('.tabs .active')?.focus({preventScroll:true});break;
 case 'catalog-more':if(skillCursor&&!skillMessage)await loadSkillCatalog(true);break;
 case 'helpSkills':popup('Skill estimates',explain());break;
 case 'skill':{
    const s=skillProfile(page==='plays'&&detail?[selected()]:range).find(x=>x.skill===val);
    const baseline=skillProfile(plays).find(x=>x.skill===val);
    popup(val,`<p>${s.notes?fmt(s.clean)+' of '+fmt(s.notes)+' targets were clean across '+s.samples+' plays. '+s.lost+' had no matching press. '+s.offTarget+' of those had a nearby press outside the circle.':'No sample in this range yet. Import more replays to measure this skill.'}</p>${skillEvidence(s)}<p>${baseline.notes?'All-time clean rate · '+fmt(baseline.rate,1)+'% from '+fmt(baseline.notes)+' targets in '+fmt(baseline.samples)+' plays.':''}</p><p>${advice[val]}</p>
    <div class="row">${btn('train','Build drill','crosshair','primary','data-val="'+val+'"')}${btn('find','Find maps','search','secondary','data-val="'+val+'"')}</div>`);break;}
 case 'find':go('maps');skill=val;render();break;
 case 'generate':await run('Composing three difficulties…',async()=>{
    const blob=await request('drill',{...drill,seed:Math.floor(Math.random()*2147483647)},true);
    const url=URL.createObjectURL(blob),a=document.createElement('a');a.href=url;a.download='Orbit - '+skill+' '+drill.bpm+' BPM.osz';a.click();setTimeout(()=>URL.revokeObjectURL(url),60000);notice('Practice pack ready. Open the .osz in osu! to play.')
 });break;
 case 'fetch':await run('Downloading and analyzing replay…',async()=>{
    const playback=await request('fetch',{key:val});
    await load(playback);
 });break;
 case 'download-replays':case 'stop-replays':await controlDownloads(act==='download-replays');break;
 case 'cache-clear':showClearCache();break;
 case 'confirm-cache-clear':modal.close();await run('Clearing downloaded replay files…',async()=>{
   try{await request('replay-clear',{confirm:'CLEAR CACHE'})}finally{await load()}
   notice('Cache cleared. Scores and skill analysis kept.');
 });break;
 case 'online':await onlineSearch();break;
 case 'mostnext':mostPage++;await onlineSearch();break;
 case 'mostprev':mostPage--;await onlineSearch();break;
 case 'history':await run('Looking up your scores…',async()=>{
    const response=await request('history',{id:+val});await load();
    const scores=plays.filter(p=>model(p).id===+val);
    popup('Map history',`<p>${response.count} retained scores returned by osu!. Click a play to inspect or download its replay.</p>${playsTable(scores,true)}`);
 });break;
 case 'hosted':await startLogin();break;
 case 'copy-login':{
   const field=$('#auth-url');if(!field?.value)break;
   field.focus();field.select();
   try{await navigator.clipboard.writeText(field.value);$('#dialog-title').textContent='Sign-in link copied'}
   catch{$('#dialog-title').textContent='Press Ctrl+C to copy the link'}
   break;
 }
 case 'disconnect':await run('Disconnecting…',async()=>{await request('disconnect',{});online=[];metric='Accuracy';await load()});break;
 case 'clear':popup('Delete Orbit history?',`<p>This removes all local charts, replays, profile history and saved login from Orbit on this PC. This cannot be undone.</p><form id="clear"><label>Type CLEAR to confirm<input required name="confirm" pattern="CLEAR"></label><button type="submit" class="btn secondary danger">Delete local history</button></form>`);break;
 case 'quit':closed=true;await request('quit',{}).catch(()=>{});shell.innerHTML='<main><h1>Orbit closed</h1><p>You can close this tab. Run Orbit again to reopen the tracker.</p></main>';break;
 }
 if(act==='replay')modal.close();
});
document.addEventListener('submit',async e=>{
 e.preventDefault();const form=Object.fromEntries(new FormData(e.target));modal.close();
 if(e.target.id==='replay-settings')await saveReplaySettings(form);
 if(e.target.id==='skill-search')await onlineSearch();
 if(e.target.id==='clear')await run('Removing local history…',async()=>{await request('clear',form);person='';metric='Accuracy';await load();notice('Orbit history cleared.')});
});
document.addEventListener('input',e=>{
 if(e.target.id==='search'){search=e.target.value;viewLimit=25;$('#results').innerHTML=page==='plays'?playResults():mapsList()}
 if(e.target.id.startsWith('d-'))updateStudio();
});
document.addEventListener('change',async e=>{
 const el=e.target;
 switch(el.id){
 case 'auto-updates':await updateApp('update-settings',{automatic:el.checked});break;
 case 'auto-sync':
    el.disabled=true;
    try{
       await request('auto-sync',{enabled:el.checked});
       db.autoSync=el.checked;
       await refreshLibrary();
       paintSync();
    }catch(error){el.checked=db.autoSync;notice(error.message,true)}
    finally{el.disabled=false}
    break;
 case 'files':addFiles([...el.files]);el.value='';break;
 case 'range':limit=+el.value;compute();skill=focus.skill;render();$('#range').focus();break;
 case 'person':modal.close();person=el.value;metric='Accuracy';compute();go('overview');break;
 case 'metric':metric=el.value;$('#graph').innerHTML=drawGraph();attachGraph();break;
 case 'pulse':drill.pulse=el.value==='pulse';updateStudio();break;
 case 'bars':updateStudio();break;
 case 'filter':filter=el.value;viewLimit=25;$('#results').innerHTML=playResults();break;
 case 'skill-stars':skillStars=el.value;skillTerm=$('#skill-query').value.trim();viewLimit=25;await loadSkillCatalog(false,true);break;
 case 'skill':skill=el.value;viewLimit=25;
   if(catalogMode()&&db.connected){skillTerm=$('#skill-query')?.value.trim()||'';await loadSkillCatalog(false,true)}
   else $('#results').innerHTML=mapsList();break;
 }
});
document.addEventListener('dragover',e=>e.preventDefault());
document.addEventListener('drop',e=>{e.preventDefault();addFiles([...e.dataTransfer.files])});
run('Loading your library…',async()=>{
 db=await request('state');
 const auth=address.searchParams.get('auth');
 const authMessages={
  connected:'Account connected.',retry:'Connected. The first account sync was interrupted.',
  denied:'Access declined. Connect again when you’re ready.',expired:'Sign-in expired. Select Connect osu! and use the newest tab.',
  network:'Can’t reach the sign-in service. Check your connection and try again.',
  client:'osu! rejected Orbit’s registration. The publisher needs to fix it. Local replays are available.',
  unavailable:'The sign-in service is unavailable. Try again in a few minutes.',
  storage:'Windows couldn’t save the login. Check free space and access to your profile folder.',
  error:'Sign-in didn’t finish. Please try again from Orbit.'
 };
 if(auth){history.replaceState({},'',location.pathname);page=auth==='connected'?'overview':'settings'}
 compute();render();
 if(auth){
    const success=auth==='connected'||auth==='retry';
    const text=Object.hasOwn(authMessages,auth)?authMessages[auth]:authMessages.error;
    if(success)notice(text);
    else $('.settings .card').insertAdjacentHTML('afterbegin','<p role="alert" class="note">'+esc(text)+'</p>');
 }
});
// A hidden window only suspends painting. The desktop service continues syncing.
let readingSync=false;
function paintSync(){
 const label=$('#sync-label');
 if(label)label.textContent=db.syncStatus?.running?'Syncing…':'Sync now';
 const status=$('#sync-status');
 if(status)status.textContent=syncMessage();
}
async function refreshLibrary(){
 const before=db,fresh=await request('state');
 if(db!==before||loading||closed)return;
 if(!db.player&&fresh.player&&!detail)person=String(fresh.player.id);
 db=fresh;compute();watchDownloads();
 const source=$('#source-summary'),warnings=$('#folder-notices');
 if(source)source.innerHTML=sourceSummary();
 if(warnings){warnings.hidden=!db.notices.length;warnings.textContent=db.notices.join(' ')}
 if(page!=='overview'&&before.player?.id!==db.player?.id&&!detail){
    const profile=$('.profile'),name=users.find(x=>x[0]===person)?.[1].name||'Local';
    if(profile){
      profile.setAttribute('aria-label','Choose player profile, '+name);
      profile.querySelector('.avatar').textContent=name.slice(0,1).toUpperCase();
      profile.querySelector('strong').textContent=name;
      profile.querySelector('small').textContent=account?(db.connected?'Connected':'Offline'):'Local profile';
    }
 }
 paintSync();
 if(page==='settings'){
   if($('#account-line'))$('#account-line').innerHTML=accountLine();
   if($('#cache-usage')){
     $('#cache-usage').innerHTML=cacheUsage(db.replayCache);
     $('[data-do="cache-clear"]').disabled=!db.replayCache.usedBytes;
   }
   const paths=$('#folder-paths');
   if(paths&&!paths.contains(document.activeElement))paths.innerHTML=folderRow('lazer')+folderRow('stable');
   return;
 }
 if(modal.open||page==='training'||page==='pp'||page==='guide')return;
 if(page==='plays'){
   if(detail){
     const p=selected();
     if(!$('#field')&&p?.analysis&&(!$('.saved-review')||canWatch(p)))render();
     else if(p&&!p.analysis&&!$('#replay-body')?.contains(document.activeElement))$('#replay-body').innerHTML=pendingPlay(p);
     return;
   }
   if($('#results')&&!$('#results').contains(document.activeElement))$('#results').innerHTML=playResults();
   if(!$('#download-status')?.contains(document.activeElement))updateQueue();
   return;
 }
 if(page==='maps'){
   if(!catalogMode()&&$('#results')&&!$('#results').contains(document.activeElement))$('#results').innerHTML=mapsList();
   return;
 }
 if(!$('#content').contains(document.activeElement)||document.activeElement===$('#content'))render();
 else refreshOverview=true;
}
async function checkSync(){
 if(!db?.syncStatus||closed||loading||readingSync||document.hidden||modal.open)return;
 readingSync=true;
 try{
   const before=db,status=await request('sync-status');
   if(before!==db||loading)return;
   if(status.revision!==db.syncStatus.revision)await refreshLibrary();
   else{db.syncStatus=status;paintSync()}
 }catch{ /* A later poll will pick up the same revision. */ }
 finally{readingSync=false}
}
setInterval(checkSync,3000);
document.addEventListener('visibilitychange',()=>{if(!document.hidden)checkSync()});
