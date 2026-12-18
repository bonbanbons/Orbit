'use strict';
// Prefer the signed-in search response. Fall back to osu-web's standard-mode
// calculateRecommendedStarDifficulty() only if the profile has synced pp.
function starAdvice(rows,maps,profile){
 const supplied=profile?.recommendedDifficulty;
 const official=supplied>0?supplied:profile&&Number.isFinite(profile.pp)?(profile.pp>0?.195*profile.pp**.4:1):null;
 const pool=[],seen=new Set();
 for(const p of rows){
   const m=maps[p.hash];
   if(!(m?.stars>0)||m.creator==='Orbit'||p.custom||p.rate!==1||p.mods.some(x=>!['NM','CL'].includes(x))||seen.has(p.hash))continue;
   seen.add(p.hash);pool.push(p);
   if(pool.length===40)break;
 }
 const clears=pool.filter(p=>p.passed).slice(0,20);
 const center=median((clears.length?clears:pool).map(p=>maps[p.hash].stars));
 if(!center)return {official,fromApi:supplied>0,orbit:null,reason:'Play a rated difficulty without mods for a starting point.'};
 const near=pool.filter(p=>Math.abs(maps[p.hash].stars-center)<=.4);
 const pass=near.filter(p=>p.passed);
 const acc=median(pass.map(p=>p.accuracy));
 const matched=near.filter(measured).filter(p=>p.analysis.version>=2&&p.analysis.hitCountsMatch!==false&&Number.isFinite(p.analysis.comboRisks));
 const risks=matched.length>=3?median(matched.map(p=>p.analysis.comboRisks/Math.max(1,p.analysis.considered))):null;
 const stable=near.length>=3;
 let step=0;
 if(!pass.length)step=-.35;
 else if(stable){
    if(pass.length/near.length<.65||acc<87)step=-.3;
    else if(risks>.03||acc<93)step=-.15;
    else if(acc>=97&&pass.length/near.length>=.9&&median(pass.map(p=>p.misses))<=1&&(risks==null||risks<.01))step=.2;
 }
 const orbit=clamp(center+step,.1,20);
 const reason=(stable?'':'Early estimate · ')+pass.length+'/'+near.length+' nearby maps cleared'+(acc==null?'':' · '+pct(acc)+' median accuracy');
 return {official,fromApi:supplied>0,orbit,reason,center,step,risks,charts:near.length};
}
function levels(){return starAdvice(plays,db.maps,account)}
function levelPanel(){
 const l=levels();
 const pick=(key,name,stars,sub)=>`<button type="button" data-do="difficulty" data-val="${key}" ${stars?'':'disabled'} title="${stars?'Find nearby '+esc(skill)+' beatmaps':esc(sub)}">
  <span class="star-source">${ico('star',15)}${name}</span><strong>${stars?fmt(stars,2)+' ★':'—'}</strong>
  <small>${esc(sub)}</small>${stars?ico('chevron-right',16):''}</button>`;
 return `<section class="card levels"><div><h2>Practice difficulty</h2>${btn('level-help','How it works','info','plain more')}</div>
 ${pick('osu','osu! pick',l.official,l.fromApi?'From osu! beatmap search':l.official?'From profile pp':'Connect osu! to compare')}
 ${pick('orbit','Orbit pick',l.orbit,l.reason)}</section>`;
}
function levelHelp(){
 const l=levels();
 return `<p>osu! supplies its recommended star rating through beatmap search. If unavailable, Orbit uses the ${link('https://github.com/ppy/osu-web/blob/master/app/Models/UserStatistics/Model.php#L81-L91','osu!standard formula')} with your synced pp.</p>
 <p>Orbit uses your latest attempt on each of up to 40 different unmodded maps. It starts at the median star rating of up to 20 clears, then checks pass rate, accuracy and estimated combo risks within 0.40 ★. Training packs are excluded.</p>
 ${l.orbit?`<p><b>${fmt(l.center,2)} ★ baseline</b> · ${esc(l.reason)}. ${l.step<0?'The target is lower to give you room to work on consistency.':l.step>0?'Try a small step up after your consistent clears.':'Practice at this level to build consistency.'}</p>`:''}
 <p>Select either rating to find nearby beatmaps for the current skill. Star ratings describe overall difficulty. Different patterns at the same rating can still feel harder.</p>`;
}

function updatePanel(u){
 if(!u)return '';
 const active=['checking','downloading','ready'].includes(u.state);
 return `<div class="row spread"><h2>App updates</h2><b class="version">Orbit ${esc(u.version)}</b></div>
 <p>Orbit checks GitHub at launch and daily. Verified updates install when you close the app and take effect the next time you open it.</p>
 <div class="row spread"><label class="local-toggle"><input type="checkbox" id="auto-updates" ${u.automatic?'checked':''} ${u.supported?'':'disabled'}>Automatic updates</label>
 ${btn('update-check',u.automatic?'Check now':'Check and install','refresh-cw','secondary small',u.supported&&!active?'':'disabled')}</div>
 <p class="caption" role="status">${esc(u.message||'Waiting for the next check.')}${u.lastChecked?' · '+esc(full(u.lastChecked)):''}</p>`;
}
function paintUpdate(u){
 if(!db||!u)return;
 const before=db.updates;
 db.updates=u;
 if(before?.state==='ready'&&u.state!=='ready')$('#update-ready')?.remove();
 if(u.state==='ready'&&before?.state!=='ready'){
   notice('An update is ready. Close Orbit to install it.');
   if(!$('#update-ready'))$('.railfoot')?.insertAdjacentHTML('afterbegin',btn('nav','Update ready','download','plain more','id="update-ready" data-val="settings"'));
 }
 const region=$('#app-updates');
 if(!region||region.dataset.update===JSON.stringify(u))return;
 region.dataset.update=JSON.stringify(u);
 const restore=region.contains(document.activeElement)?document.activeElement.id:'';
 region.innerHTML=updatePanel(u);
 if(restore)document.getElementById(restore)?.focus({preventScroll:true});
}
let checkingUpdates=false,updateRequest=0;
async function updateApp(action,body){
 if(checkingUpdates&&action==='update-status')return;
 checkingUpdates=true;
 const id=++updateRequest;
 try{
    const result=await request(action,body);
    if(id===updateRequest)paintUpdate(result);
 }
 catch(e){
   if(id===updateRequest&&action!=='update-status'){
     if($('#auto-updates'))$('#auto-updates').checked=db.updates.automatic;
     notice(e.message,true);
   }
 }finally{if(id===updateRequest)checkingUpdates=false}
}
setInterval(()=>{
 if(!db?.updates?.supported||closed||document.hidden||loading)return;
 if(page==='settings'||['idle','checking','downloading'].includes(db.updates.state)&&db.updates.automatic)updateApp('update-status');
},4000);

let currentReview=null;
const stamp=t=>sec(Math.max(0,t))+'.'+String(Math.floor(Math.max(0,t)%1000)).padStart(3,'0');
const pressTime=h=>h.tap??h.offset;
function describeHit(h,stats){
 const tap=pressTime(h);
 const units=(value,suffix)=>fmt(Math.abs(value),1)+' '+suffix;
 const delta=h.margin??(tap==null?null:stats.window-Math.abs(tap));
 const timing=tap==null?'No nearby press':Math.abs(tap)<.05?'On time':units(tap,'ms')+(tap<0?' early':' late');
 const margin=delta==null?'No timing estimate':units(delta,'ms')+(delta<0?' outside Great':' inside Great');
 const aim=h.error==null?'Unknown':units(h.error,'px')+(h.direction&&h.direction!=='center'?' '+h.direction:' from center');
 const edge=h.edge==null?'No aim estimate':units(h.edge,'px')+(h.edge<0?' outside circle':' inside circle');
 const name={'off-target':'Aim outside circle','no-press':'No matched press','early':'Early tap','late':'Late tap','slider-release':'Slider release','centered':'On target'}[h.reason]||h.outcome;
 let cue='';
 if(h.reason==='slider-release')cue='Neither input was held at a possible slider '+(h.checkpoint==='repeat'?'repeat':'tick')+' at '+stamp(h.riskTime)+'. Hold through the turn or tick.';
 else if(h.reason==='no-press')cue='No unused press could be matched. Check for a skipped tap or a held key before this note.';
 else if(h.reason==='off-target')cue=h.aim==='overshoot'?'The tap landed beyond the target along this jump. Shorten the movement before tapping.':h.aim==='undershoot'?'The tap landed short along this jump. Finish the movement before tapping.':'The nearest unused press was outside the circle. Aim toward the center before tapping.';
 else if(delta<0)cue='Tap '+units(delta,'ms')+(tap<0?' later':' earlier')+' to reach the Great window.'+(h.judgement==='Ok'||h.judgement==='Meh'?' A 100 or 50 still keeps combo.':'');
 else cue='Keep this spacing and tempo. Great is the highest standard judgement. Exact timing is 0 ms.';
 if(['held','pass-through','late-arrival','slowing','rushing','extraTargets'].includes(inputIssue(h)))
   cue=practiceCue(inputIssue(h));
 return {timing,margin,aim,edge,name,cue};
}
function notePanel(h,i,stats,radius,hits){
 const d=describeHit(h,stats),tap=pressTime(h);
 const scale=Math.max(1,stats.window*2.15,Math.abs(tap||0)*1.12);
 const ring=25,x=68+(h.dx||0)*ring/radius,y=68+(h.dy||0)*ring/radius;
 const grade={Great:'Great · 300',Ok:'Ok · 100',Meh:'Meh · 50',Miss:'Miss'}[h.judgement];
 return `<div class="row spread"><span class="eyebrow">Object ${fmt(i+1)} · ${esc(h.kind)}</span><b>${stamp(h.t)}</b></div>
 <div class="hit-readout"><svg viewBox="0 0 136 136" role="img" aria-label="${esc(d.aim)}">
  <circle cx="68" cy="68" r="65" fill="#0e0c18" stroke="#514063"/><circle cx="68" cy="68" r="42" fill="none" stroke="#493656" stroke-dasharray="2 6"/>
  <circle cx="68" cy="68" r="25" stroke="#dc87ff" fill="#8c30e844" stroke-width="1.8"/>
  <path d="M58 68H78 M68 58V78" stroke="#ffcfef" stroke-width="1.5"/>
  ${h.dx!=null?`<path d="M68 68 L${x} ${y}" stroke="#ffca70" stroke-dasharray="3 3"/><circle cx="${x}" cy="${y}" r="5" stroke="#fff" fill="#ffae40" />`:''}</svg>
  <div><h2>${esc(d.name)}</h2><b>${esc(d.aim)}</b><small>${esc(d.edge)}</small>
  <small>${h.comboRisk?'Possible combo break':grade?'Estimated '+grade:'Slider head estimate'}</small></div></div>
 <div class="row spread meter-labels"><strong>${d.timing}</strong><span>${d.margin}</span></div>
 <div class="offset-rail"><i style="width:${100*stats.window/scale}%"></i>${tap==null?'':'<b style="left:'+(50+50*tap/scale)+'%"></b>'}</div>
 <div class="row spread caption"><span>Early</span><span>Great ±${fmt(stats.window,1)} ms</span><span>Late</span></div>
 ${instantDetail(h,i,hits)}
 <p>${esc(d.cue)}</p>
 ${btn('train-hit','Train this pattern','wand-sparkles','primary','data-val="'+i+'"')}`;
}
function reviewSummary(p,stats,hits){
 const risks=hits.filter(h=>h.comboRisk).length;
 const slider=hits.filter(h=>h.reason==='slider-release').length;
 const mismatch=stats.hitCountsMatch===false;
 const note=mismatch?'Estimated hit totals differ from the saved score. Use the marked notes as practice leads only.':stats.hitCountsMatch?'Estimated totals match the score. Individual locations are approximate.':'The saved score is authoritative. Exact positions and combo resets cannot be verified.';
 const comparison=mismatch?'<div class="judgement-check"><b>300 / 100 / 50 / miss</b><div>Saved · '+[p.great,p.ok,p.meh,p.misses].map(n=>fmt(n)).join(' / ')+
   '</div><div>Estimated · '+['Great','Ok','Meh','Miss'].map(name=>fmt(hits.filter(h=>h.judgement===name).length)).join(' / ')+'</div></div>':'';
 return `<section class="card pad risk-report"><h2>Combo review</h2>
 <div class="risk-row"><div class="risk-ring" style="--fill:${stats.considered?100*stats.matched/stats.considered:0}%">
 <b>${stats.considered?fmt(100*stats.matched/stats.considered,1)+'%':'—'}</b><small>matched</small></div>
 <div class="risk-metrics">
 ${[['Saved misses',p.misses],['Possible breaks',risks],['Off target',hits.filter(h=>h.reason==='off-target').length],['No matched tap',hits.filter(h=>h.reason==='no-press').length],['Slider releases',slider]].map(([k,n])=>'<div><span>'+k+'</span><b>'+fmt(n)+'</b></div>').join('')}
 </div></div>
 ${comparison}<p class="caption">${esc(note)} Possible breaks include unmatched heads and suspected slider releases. A late tap can cost accuracy while keeping combo.</p></section>`;
}
function setupReview(p,data,seek){
 const {hits,stats,radius}=data;
 currentReview={play:p.key,hits};
 const filter=$('#note-filter'),selector=$('#note-picker'),panel=$('#selected-note');
 const indices=hits.map((_,i)=>i);
 let list=[],index=0;
 function choose(i,jump=true){
    index=i;selector.value=String(i);
    const at=list.indexOf(i);
    $('#note-prev').disabled=at===0;$('#note-next').disabled=at===list.length-1;
    currentReview.index=i;
    $('#trace-caption').textContent=[hits[i].motion?.pathPx!=null?'Teal shows your recorded jump. Dashes connect the targets.':'',hits[i].input?.extraX!=null?'Orange marks the nearest extra press.':''].filter(Boolean).join(' ');
    panel.innerHTML=notePanel(hits[i],i,stats,radius,hits);
    const hit=hits[i],time=hit.checkpoint?hit.riskTime:Math.round(hit.t+(hit.tap||0)*p.rate);
    if(jump)seek(i,time,hit);
 }
 function rebuild(){
   const test=reviewGroups.find(([key])=>key===filter.value)[2];
   list=indices.filter(i=>test(hits[i]));
   if(!list.length){filter.value='all';list=indices}
   selector.innerHTML=list.map(i=>option(i,index,'#'+(i+1)+' · '+stamp(hits[i].riskTime??hits[i].t)+' · '+hits[i].outcome+(hits[i].input?.extra?' · +'+hits[i].input.extra:''))).join('');
   const first=list.find(i=>(hits[i].riskTime??hits[i].t)>=stats.worst)??list[0];
   choose(first);
 }
 selector.onchange=()=>choose(+selector.value);
 document.querySelectorAll('[data-review]').forEach(button=>button.onclick=()=>{
    filter.value=button.dataset.review;
    rebuild();filter.focus({preventScroll:true});
    $('.inspector').scrollIntoView({block:'start'});
 });
 filter.onchange=rebuild;
 $('#note-prev').onclick=()=>choose(list[list.indexOf(index)-1]);
 $('#note-next').onclick=()=>choose(list[list.indexOf(index)+1]);
 rebuild();
 return {track(t){
    let low=0,high=hits.length;
    while(low<high){const mid=(low+high)>>1;if(hits[mid].t<=t)low=mid+1;else high=mid}
    const next=Math.max(0,low-1);
    if(index===next||filter.value!=='all')return;
    choose(next,false);
 }};
}

// Filters are also used by the replay overview, so its counts and navigation agree.
const reviewGroups=[
 ['combo','Possible breaks',h=>h.comboRisk],
 ['errors','Practice notes',h=>h.reason!=='centered'],
 ['extras','Extra presses',h=>h.input?.extra>0],
 ['missed','Missing taps',h=>h.reason==='no-press'],
 ['aim','Off target',h=>h.reason==='off-target'],
 ['jumps','Jumps',h=>h.kind==='Jumps'],
 ['streams','Streams & bursts',h=>h.run>=5],
 ['all','All objects',()=>true]
];
function reviewFilters(hits){
 return reviewGroups.map(([key,title,match])=>[key,title,hits.filter(match).length])
   .filter(([,title,count])=>count).map(([key,title,count])=>[key,title+' ('+fmt(count)+')']);
}
function movementSummary(hits){
 const count=fn=>hits.filter(fn).length,extra=hits.reduce((n,h)=>n+(h.input?.extra||0),0);
 const rapid=hits.reduce((n,h)=>n+(h.input?.rapid||0),0);
 const runs=hits.filter(h=>h.runIndex===2&&h.motion?.runKind);
 const faster=runs.filter(h=>h.motion.runKind==='rushing').length,slower=runs.filter(h=>h.motion.runKind==='slowing').length;
 const jumps=count(h=>h.motion?.pathPx!=null);
 function jump(group,title,value,line){
   const enabled=hits.some(reviewGroups.find(([id])=>id===group)[2]);
   return '<button type="button" data-review="'+group+'" '+(enabled?'':'disabled')+'><span>'+title+'</span>'+
     '<strong>'+fmt(value)+'</strong>'+(enabled?ico('chevron-right',17):'')+'<small>'+line+'</small></button>';
 }
 return '<section class="card pad motion-summary"><h2>Movement &amp; inputs</h2><div>'+
    jump('jumps','Jump paths',jumps,count(h=>h.motion?.pathKind==='pass-through')+' crossed before tapping · '+count(h=>h.motion?.pathKind==='late-arrival')+' arrived late')+
    jump('streams','Timed runs',runs.length,faster+' rushing · '+slower+' slowing')+
    jump('extras','Extra presses',extra,rapid+' within 35 ms of a tap')+
    jump('missed','Missing taps',count(h=>h.reason==='no-press'),count(h=>h.input?.held)+' with a key held on target')+
    '</div><p class="caption">Select a group to review the notes. Extra presses can be intentional. Key sides refer to osu! inputs. A repeated side alone doesn’t count as a miss.</p></section>';
}
function instantDetail(h,i,hits){
 const m=h.motion,k=h.input,lines=[];
 if(k){
    const side={left:'Left',right:'Right',both:'Both'}[k.side];
    if(k.held)lines.push('Key already held on target');
    else if(side)lines.push(side+(side==='Both'?' keys together':' input')+(k.repeated?' · Same side again':''));
    if(k.extra){
       let detail='+'+k.extra+' extra'+(k.rapid?' · '+k.rapid+' rapid':'');
       if(k.extraOffset!=null){
         const side={left:'left',right:'right',both:'both'}[k.extraSide];
         detail+=' · '+(k.extra>1?'Nearest ':'')+(side||'tap')+' '+(k.extraOffset===0?'on time':fmt(Math.abs(k.extraOffset),1)+' ms '+(k.extraOffset<0?'early':'late'));
       }
       lines.push(detail);
    }
 }
 let strip='';
 if(h.run>=5){
    const from=i-h.runIndex+1,end=Math.min(from+h.run,hits.length);
    const start=Math.max(from,Math.min(i-7,end-15)),slice=hits.slice(start,Math.min(end,start+15));
    const labels={rushing:'Rushing',slowing:'Slowing',uneven:'Uneven',steady:'Steady'};
    const drift=m?.runDriftMs;
    lines.push('Note '+h.runIndex+' of '+h.run+(m?.runKind?' · '+labels[m.runKind]:'')+
       (drift!=null?' · '+fmt(Math.abs(drift),1)+' ms '+(drift>0?'later':drift<0?'earlier':'change')+' by end':''));
    if(m?.firstError)lines.push('First issue on note '+m.firstError);
    if(m?.cadenceMs!=null)lines.push('Tap gap '+fmt(Math.abs(m.cadenceMs),1)+' ms '+(m.cadenceMs>0?'longer':m.cadenceMs<0?'shorter':'off'));
    strip='<div class="key-strip" role="img" aria-label="Nearby inputs, left, right, both or missing. Highlight marks this note.">'+slice.map((item,n)=>{
      const label=({left:'L',right:'R',both:'B'})[item.input?.side]||'–';
      return '<span '+(i===start+n?'class="here" ':'')+'data-issue="'+(item.reason!=='centered'||item.input?.extra>0)+'">'+label+'</span>';
    }).join('')+'</div>';
 }
 if(m?.pathPx!=null){
    const names={'pass-through':'Passed through','late-arrival':'Arrived after tap',short:'Stopped short',wide:'Wide approach',curved:'Curved path',direct:'Direct path'};
    lines.push((names[m.pathKind]||'Jump path')+' · '+fmt(m.pathPx)+' px traveled'+(m.directPx!=null?' · '+fmt(m.directPx)+' px straight':''));
    if(m.deviationPx!=null)lines.push(fmt(m.deviationPx,1)+' px sideways at most');
    if(m.entryMs!=null)lines.push('First inside '+(m.entryMs===0?'at tap':fmt(Math.abs(m.entryMs),1)+' ms '+(m.entryMs<0?'before':'after')+' tap'));
    else if(m.closestPx!=null)lines.push('Closest sample '+fmt(m.closestPx,1)+' px from center');
 }else if(h.kind==='Jumps')lines.push('Too few samples to trace this jump');
 return lines.length?'<div class="input-detail">'+lines.map(line=>'<span>'+esc(line)+'</span>').join('')+strip+'</div>':'';
}
function skillEvidence(s){
 let facts=[];
 if(s.jumpPaths)facts.push(fmt(s.jumpPaths)+' jump paths · '+fmt(s.passThrough)+' crossed before tapping · '+fmt(s.lateArrival)+' reached after tapping');
 if(s.runs)facts.push(fmt(s.runs)+' timed runs · '+fmt(s.rushing)+' rushing · '+fmt(s.slowing)+' slowing');
 if(s.extraPresses)facts.push(fmt(s.extraPresses)+' extra presses · '+fmt(s.rapidPresses)+' within 35 ms of an assigned tap');
 if(s.heldInputs)facts.push(fmt(s.heldInputs)+' unpressed targets with an input already held');
 return facts.map(line=>'<p>'+line+'</p>').join('');
}
