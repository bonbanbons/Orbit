'use strict';

// Catalog data comes from osu!. The performance model always runs inside Orbit.
// https://github.com/MaxOhn/rosu-pp-js/releases/tag/v4.0.1
// https://osu.ppy.sh/wiki/en/Performance_points/Weighting_system
const Gain = (()=>{
  const accGoals=[90,93,95,97,98,99,100];
  const allowed=new Set(['NM','HD','HR','DT','NC','HT','EZ','FL','SD','PF','SO','NF','CL','TD']);
  const valid=p=>p.passed&&!assisted(p)&&!p.custom&&p.mods.every(m=>allowed.has(m));
  const own=(m)=>m?.id>0&&m.creator!=='Orbit';
  const local=m=>m.hasChart!==false&&m.objects>0&&/^[a-f0-9]{32}$/i.test(m.hash);
  const best=(scores,id,pp)=>{
    if(Number.isFinite(pp)&&pp>0&&pp>(scores.get(id)||0))scores.set(id,pp);
  };
  function weighted(scores){
    return Array.from(scores.values()).sort((a,b)=>b-a).slice(0,200)
      .reduce((total,value,index)=>total+value*Math.pow(.95,index),0);
  }
  // One best result per difficulty. Inserting a score also changes the weights below it.
  function delta(scores,id,pp,base=weighted(scores)){
    if(!scores.size)return null;
    if(pp<=(scores.get(id)||0))return 0;
    const after=new Map(scores);
    after.set(id,pp);
    return Math.max(0,weighted(after)-base);
  }
  function profile(records,maps){
    const recent=records.filter(p=>valid(p)&&own(maps[p.hash])&&maps[p.hash].stars>0&&p.rate===1&&!p.mods.some(m=>['HR','EZ'].includes(m))).slice(0,80);
    const solid=recent.filter(p=>p.accuracy>=90&&p.misses<=5);
    const basis=solid.length>=4?solid:recent;
    const aim=median(basis.map(p=>p.accuracy))??95;
    const stars=median(basis.map(p=>maps[p.hash].stars))??2.5;
    const target=accGoals.find(v=>v>=clamp(aim,90,99));
    return {stars:clamp(stars-(aim<87?.35:0),.5,12),target,samples:basis.length};
  }
  function inputs(records,maps,goal,mod){
    const prior=new Map(),verified=new Map(),catalog=new Map();
    for(const p of records){
      const m=maps[p.hash];if(!own(m))continue;
      if(!prior.has(m.id))prior.set(m.id,[]);
      prior.get(m.id).push(p);
      if(p.passed&&m.ranked!==false)best(verified,m.id,p.pp);
    }
    for(const m of Object.values(maps)){
      if(!own(m)||!local(m)||m.ranked===false)continue;
      const old=catalog.get(m.id);
      if(!old||m.ranked===true&&old.ranked!==true)catalog.set(m.id,m);
    }
    const verifiedMaps=[...catalog.values()].filter(m=>m.ranked===true);
    const uncertainMaps=[...catalog.values()].filter(m=>m.ranked==null);
    const baseline=verifiedMaps.filter(m=>prior.has(m.id)&&!verified.has(m.id))
      .sort((a,b)=>b.stars-a.stars).slice(0,160);
    const target=mod==='HR'?goal.stars*.80:goal.stars;
    const feasible=m=>!m.stars||m.stars>=target-.95&&m.stars<=target+.65;
    const pool=(verifiedMaps.length?verifiedMaps:uncertainMaps).filter(feasible)
      .sort((a,b)=>Math.abs((a.stars||target)-target)-Math.abs((b.stars||target)-target));
    // Reserve slots for both improvements and new songs, then fill the rest by proximity.
    const selected=new Set([...pool.filter(m=>prior.has(m.id)).slice(0,28),
        ...pool.filter(m=>!prior.has(m.id)).slice(0,28),...pool.slice(0,96)].slice(0,96));
    return {prior,verified,selected,baseline,work:[...new Set([...selected,...baseline])],eligible:verifiedMaps.length};
  }
  function result(rosu,chart,args){
    let calc,out;
    try{
      calc=new rosu.Performance(args);out=calc.calculate(chart);
      return out.pp;
    }finally{out?.free();calc?.free()}
  }
  function measure(rosu,bytes,previous,scenario){
    let chart,calc,attr;
    try{
      chart=new rosu.Beatmap(bytes);
      if(chart.mode!==0||chart.isSuspicious()||!chart.nObjects||chart.nObjects>25000)return null;
      let existing=0;
      for(const p of previous.filter(valid).slice(0,16)){
        const stable=p.source==='stable'||p.mods.includes('CL');
        const mods=p.mods.filter(m=>m!=='CL'&&m!=='NM');
        if(p.combo<=0||p.accuracy<=0||p.accuracy>100)continue;
        try{
          const value=result(rosu,chart,{mods,lazer:!stable,combo:p.combo,accuracy:p.accuracy,misses:p.misses});
          if(Number.isFinite(value))existing=Math.max(existing,value);
        }catch{/* An incompatible mod set cannot establish a local baseline. */}
      }
      if(!scenario)return {existing};
      const {lazer,mod}=scenario;
      const settings={lazer,mods:mod==='NM'?0:mod};
      calc=new rosu.Difficulty(settings);attr=calc.calculate(chart);
      const stars=attr.stars,combo=attr.maxCombo;
      const goals=accGoals.map(accuracy=>result(rosu,attr,{...settings,accuracy,combo,misses:0,
        ...(lazer?{sliderEndHits:chart.nSliders,largeTickHits:attr.nLargeTicks}:{})}));
      if(!goals.every(n=>Number.isFinite(n)&&n>=0)||!Number.isFinite(stars)||combo<1)return null;
      return {existing,stars,combo,goals};
    }finally{attr?.free();calc?.free();chart?.free()}
  }
  async function analyze(records,maps,goal,scenario,onProgress,alive,baselineOnly=false){
    const data=inputs(records,maps,goal,scenario.mod);
    const {prior,verified,eligible}=data;
    const selected=baselineOnly?new Set():data.selected;
    const work=baselineOnly?data.baseline:data.work;
    const scores=new Map(verified),rows=[];
    if(!work.length)return {scores,rows,prior,eligible,skipped:0,known:verified.size};
    const rosu=await import('./rosu_pp_js.js');
    await rosu.default();
    let finished=0,skipped=0,next=0;
    async function process(){
      while(next<work.length&&alive()){
        const map=work[next++],history=prior.get(map.id)||[],pick=selected.has(map);
        try{
          const file=await request('chart/'+map.hash,undefined,true);
          if(!alive())return;
          const measured=measure(rosu,new Uint8Array(await file.arrayBuffer()),
            verified.has(map.id)||map.ranked!==true?[]:history.filter(p=>p.hash===map.hash),pick?scenario:null);
          if(!measured)throw new Error('Chart unavailable');
          if(map.ranked===true)best(scores,map.id,measured.existing);
          if(pick&&measured.stars<=goal.stars+.7&&measured.stars>=goal.stars-1.1){
            rows.push({map,history,...measured});
          }
        }catch{skipped++}
        onProgress(++finished,work.length);
      }
    }
    await Promise.all([process(),process(),process()]);
    return {scores,rows,prior,eligible,skipped,known:verified.size};
  }
  const batchSize=6;
  // A page is a snapshot of matching sets. Keep the request parameters paired
  // with its opaque cursor even when the player edits the next search.
  function catalogState(base,criteria){
    return {...base,remote:true,eligible:null,criteria,queue:[],seen:new Set(),cursor:null,
      total:0,page:0,checked:0,unavailable:[],outside:0};
  }
  async function catalogPage(data,maps,fetcher=request){
    const response=await fetcher('catalog',{...data.criteria,cursor:data.cursor||''});
    const first=[],others=[],sets=new Set(),matches=[];
    for(const m of response.maps){
      if(!own(m)||m.ranked!==true||m.mode!==0||data.seen.has(m.id))continue;
      data.seen.add(m.id);
      const match=maps[m.hash],installed=local(match||{})&&match.id===m.id;
      matches.push({...m,installed,hasCover:installed&&match.hasCover});
    }
    // Surface new songs first. The player can evaluate remaining difficulties
    // or skip to another page without downloading all the charts in between.
    const distance=m=>data.criteria.stars?Math.abs(m.stars-data.criteria.stars):0;
    for(const entry of matches.sort((a,b)=>Number(a.installed)-Number(b.installed)||distance(a)-distance(b))){
      const set=entry.setId||entry.id;
      (sets.has(set)?others:first).push(entry);
      sets.add(set);
    }
    data.queue=[...first,...others];
    data.total=response.total;
    data.cursor=response.cursor&&response.cursor!==data.cursor?response.cursor:null;
    data.page++;
  }
  async function catalogBatch(data,goal,scenario,rosu,onProgress,alive,fetcher=request){
    const count=Math.min(batchSize,data.queue.length);
    for(let i=0;i<count&&alive();i++){
      const map=data.queue[0],history=data.prior.get(map.id)||[];
      onProgress(i,count,map);
      try{
        let file;
        if(map.installed){
          try{file=await fetcher('chart/'+map.hash,undefined,true)}catch{/* Local chart was moved. */}
        }
        if(!alive())return;
        file??=await fetcher('catalog-chart/'+map.id,undefined,true);
        if(!alive())return;
        const measured=measure(rosu,new Uint8Array(await file.arrayBuffer()),
          data.scores.has(map.id)?[]:history.filter(p=>p.hash===map.hash),scenario);
        if(!measured)throw new Error('Cannot calculate this chart.');
        best(data.scores,map.id,measured.existing);
        if(!goal.stars||measured.stars>=goal.stars-1.1&&measured.stars<=goal.stars+.7)
          data.rows.push({map,history,...measured});
        else data.outside++;
      }catch(error){
        if(!alive())return;
        if(/cooldown|try again later|rate limit|too many|expired|connect your|could not reach|reconnect/i.test(error.message))
          throw error;
        data.unavailable.push(map);
      }
      data.checked++;
      data.queue.shift();
      onProgress(i+1,count,null);
    }
  }
  function rank(data,options){
    const scored=[],baseline=weighted(data.scores);
    for(const item of data.rows){
      const {map,history,goals,stars}=item;
      const pp=goals[accGoals.indexOf(options.target)];
      const prev=data.scores.get(map.id)||0;
      const gain=map.ranked===true?delta(data.scores,map.id,pp,baseline):null;
      if(gain!==null&&gain<.005)continue;
      if(options.filter==='new'&&history.length||options.filter==='replay'&&!history.length)continue;
      scored.push({...item,prev,pp,gain,stars});
    }
    return scored.sort((a,b)=>(b.gain??b.pp)-(a.gain??a.pp)||b.pp-a.pp);
  }
  function view(){
    const goal=profile(plays,db.maps);
    const stable=plays.some(p=>p.source==='stable')&&!plays.some(p=>p.source==='lazer');
    return `<div id="gain">
      <div class="tabs pp-source" role="group" aria-label="Beatmap source">
        <button type="button" data-pp="online" class="active" aria-pressed="true">osu! catalog</button>
        <button type="button" data-pp="local" aria-pressed="false">On this PC</button>
      </div>
      <section class="card pad">
        <div class="row spread pp-line"><h2>Full combo goals</h2>
        <span class="tag">${goal.samples?'Based on '+goal.samples+ (goal.samples===1?' pass':' passes'):'Starter range'} near ${fmt(goal.stars,2)} ★</span></div>
        <p id="pp-intro">Search ranked osu! maps near your level, including songs you haven’t installed. Pick an accuracy you can repeat.</p>
        <div class="pp-options">
          <div><label for="pp-acc">Target accuracy</label>${choices('pp-acc','Target accuracy',accGoals.map(a=>[a,a+'%']),goal.target)}</div>
          <div><label for="pp-mod">Mods</label>${choices('pp-mod','Mods',[['NM','No Mod'],['HD','Hidden'],['HR','Hard Rock']],'NM')}</div>
          <div><label for="pp-scoring">Scoring</label>${choices('pp-scoring','Scoring',[['lazer','osu!lazer'],['stable','osu!stable']],stable?'stable':'lazer')}</div>
          <div><label for="pp-filter">Map history</label>${choices('pp-filter','Map history',[['all','All maps'],['new','Unplayed'],['replay','Played']],'all')}</div>
        </div>
        <form class="pp-query">
          <div><label for="pp-song">Song, artist or mapper</label><input type="search" id="pp-song" placeholder="All ranked maps" maxlength="64" autocomplete="off"></div>
          <div><label for="pp-stars">Target stars</label><input type="number" id="pp-stars" value="${goal.stars.toFixed(2)}" min="0.1" max="20" placeholder="Any" title="Clear for any star rating" step="0.01"></div>
          <div><label for="pp-sort">Search order</label>${choices('pp-sort','Search order',[['favourites','Most favorites'],['rating','Highest rated'],['plays','Most played'],['ranked','Newest ranked']],'favourites')}</div>
          <button type="submit" class="btn primary">Search osu!</button>
        </form>
      </section>
      <div class="pp-progress" role="status"></div>
      <div class="pp-status" aria-live="polite">Checking your library…</div>
      <div class="pp-list"></div>
      <div class="row center pp-next"></div>
      <details class="card pad pp-explain"><summary>How the estimates work</summary>
        <p>Orbit starts near the median of recent comfortable passes. Hard Rock starts from an easier base range. Clear Target stars to search all difficulties. Online search uses osu!’s ranked catalog, one results page at a time. Orbit checks six difficulties at a time, favoring new songs near your target. Results are ordered by estimated gain among the charts checked. Choose On this PC to compare up to 96 nearby local charts offline.</p>
        <p>The calculator reads actual chart data and models zero misses, full combo and the chosen accuracy. It excludes charts outside your target range after mods. Available judgements can put the result slightly above or below that accuracy. Searching a different page keeps your previous estimates for comparison.</p>
        <p>Estimated gain replaces your previous best on that difficulty, sorts the best score for each map and recalculates the weighted sum. The first score contributes 100%, the second 95%, the third 90.25%, and so on. Each gain is an independent scenario. Adding the gains together would overstate the result.</p>
        <p>Only known Ranked and Approved maps receive gain estimates. Orbit uses saved score pp when available. Missing bests are approximated from up to 16 recent passes per chart across up to 160 additional ranked local charts. Unknown slider results, missing scores, bonus pp and scoring updates can affect your actual change. Sync for a stronger baseline.</p>
        <p>${link('https://github.com/MaxOhn/rosu-pp-js/releases/tag/v4.0.1','rosu-pp-js 4.0.1')} · ${link('https://osu.ppy.sh/wiki/en/Performance_points/Weighting_system','osu! weighting')}</p>
      </details>
    </div>`;
  }
  function card(item,index,options){
    const {map,history,combo,pp,prev,gain,stars}=item;
    const recent=history.find(p=>p.analysis);
    const matching=history.filter(p=>valid(p)&&p.mods.filter(m=>m!=='CL'&&m!=='NM').join('')===(options.mod==='NM'?'':options.mod));
    const previous=matching.sort((a,b)=>b.accuracy-a.accuracy)[0];
    const reason=previous?'Best matching pass at '+pct(previous.accuracy)+', '+fmt(previous.combo)+'×, '+fmt(previous.misses)+' misses':
      history.length?'No matching pass with these mods':'Unplayed in your history';
    return `<article class="pp-map">
      <div class="row spread pp-name">${song(map,esc(map.artist)+' ['+esc(map.version)+']')}
        <span class="star">${fmt(stars,2)} ★</span></div>
      <div class="pp-values">
        <div><small>${options.target}% FC (${options.mod})</small><b>${fmt(pp,1)} pp</b></div>
        <div><small>Best known</small><b>${prev?fmt(prev,1)+' pp':'—'}</b></div>
        <div><small>Est. gain</small><b class="pp-up">${gain==null?'—':'+'+fmt(gain,2)+' pp'}</b></div>
      </div>
      <div class="row meta pp-details"><span>${fmt(combo)}× combo</span><span>${map.bpm?fmt(map.bpm)+' BPM':'BPM unknown'}</span>${map.length?'<span>'+sec(map.length*1000)+'</span>':''}
      ${map.installed===undefined?'':(map.installed?'<span class="installed">Installed</span>':'')+(map.rating>0?'<span>'+fmt(map.rating,1)+'/10 set rating</span>':'')+(map.favourites>0?'<span>'+fmt(map.favourites)+' favorites</span>':'')}</div>
      <p>${reason}</p>
      <div class="pp-actions">${link('https://osu.ppy.sh/beatmaps/'+map.id,'Open beatmap')}${recent?btn('replay','Replay','play','secondary small','data-val="'+esc(recent.key)+'"'):''}</div>
    </article>`;
  }
  function attach(){
    const area=$('#gain');if(!area)return;
    const el=selector=>area.querySelector(selector);
    const status=el('.pp-status'),list=el('.pp-list'),progress=el('.pp-progress'),next=el('.pp-next'),form=el('.pp-query');
    const records=plays,maps=db.maps,goal=profile(records,maps);
    const options=()=>({target:+el('#pp-acc').value,mod:el('#pp-mod').value,lazer:el('#pp-scoring').value==='lazer',filter:el('#pp-filter').value});
    let data,limit=8,epoch=0,remote=true,busy=false,error='';
    const action=(key,title,primary=false)=>'<button type="button" class="btn '+(primary?'primary':'secondary')+'" data-pp="'+key+'">'+title+'</button>';
    function display(){
      if(!area.isConnected)return;
      next.innerHTML='';
      if(!data)return;
      const scenario=options(),picks=rank(data,scenario);
      const mode=data.eligible===0?'Rank status unavailable. Verify eligibility on osu! before playing.':
        !data.scores.size?'No pp baseline yet. Sorted by target score.':
        (data.scores.size===data.known?'Saved pp':data.known?'Saved and estimated pp':'Local estimates')+' from '+fmt(data.scores.size)+(data.scores.size===1?' best score':' best scores')+'. Sorted by estimated gain.';
      status.textContent=mode;
      if(data.remote&&data.page){
        const page=fmt(data.checked)+(data.checked===1?' chart checked':' charts checked')+' on page '+data.page+(data.total>0?', '+fmt(data.total)+(data.total===1?' matching set':' matching sets'):'');
        status.innerHTML='<span>'+mode+'</span><span>'+page+(data.outside?', '+data.outside+' outside range':'')+'</span>';
      }
      if(picks.length){
        list.innerHTML='<div class="pp-results">'+picks.slice(0,limit).map((item,index)=>card(item,index,scenario)).join('')+'</div>';
        if(picks.length>limit)next.innerHTML+=action('more','Show more ('+(picks.length-limit)+' left)');
      }else if(busy||error){
        list.innerHTML='';
      }else{
        const label=data.rows.length?'No gains match these goals':remote?'No matching charts checked':'No nearby charts to calculate';
        const hint=data.rows.length?'Try a higher accuracy or change Map history to All maps.':remote?
          'Try a different star target or search order, or compare more ranked charts.':'Scan installed games or import ranked map files to compare your local library.';
        list.innerHTML='<div class="card">'+empty(label,hint,remote?'':btn('scan','Scan games','folder-sync','secondary')+btn('import','Import files','upload','primary'))+'</div>';
      }
      if(data.remote&&data.unavailable.length){
        list.innerHTML+='<details class="card pad pp-unavailable"><summary>'+data.unavailable.length+' charts unavailable for pp calculation</summary>'+
          data.unavailable.slice(-12).map(m=>'<p>'+link('https://osu.ppy.sh/beatmaps/'+m.id,esc(m.title+' ['+m.version+']'))+'</p>').join('')+'</details>';
      }
      if(data.remote&&!busy){
        if(data.queue.length)next.innerHTML+=action('batch','Compare '+Math.min(data.queue.length,batchSize)+' more',true);
        if(data.cursor)next.innerHTML+=action('page','Next catalog page');
      }
    }
    async function calculate(task='search'){
      if(task!=='search'&&(busy||!data?.remote))return;
      const token=++epoch,alive=()=>area.isConnected&&epoch===token;
      error='';limit=8;progress.textContent='';next.innerHTML='';
      if(task==='search'){
        data=null;list.innerHTML='';status.textContent='';
        if(remote&&!db.connected){
          busy=false;
          list.innerHTML='<div class="card">'+empty('Connect to search all ranked maps',
            'Orbit uses your scores to compare pp targets on songs across osu!. You can also check installed charts offline.',
            btn('hosted','Connect osu!','link','primary')+action('local','On this PC'))+'</div>';
          return;
        }
      }
      busy=true;
      const scenario=options();
      try{
        if(!data){
          progress.textContent='Checking your best scores…';
          const base=await analyze(records,maps,goal,scenario,(n,total)=>{
            if(alive()&&(n%8===0||n===total))progress.textContent='Checking '+n+' of '+total+' local charts…';
          },alive,remote);
          if(!alive())return;
          if(!remote){data=base;return}
          const target=clamp(+el('#pp-stars').value,0,20);
          data=catalogState(base,{stars:scenario.mod==='HR'?target*.8:target,focus:'',sort:el('#pp-sort').value,query:el('#pp-song').value.trim()});
          data.target=target;
        }
        const current=data;
        if(task!=='batch'){
          progress.textContent='Searching the osu! ranked catalog…';
          await catalogPage(current,maps);
          if(!alive())return;
        }
        const rosu=await import('./rosu_pp_js.js');
        await rosu.default();
        await catalogBatch(current,{stars:current.target},scenario,rosu,(i,n,map)=>{
          if(!alive())return;
          if(map)progress.textContent='Calculating '+(i+1)+' of '+n+' — '+map.title+' ['+map.version+']';
          else display();
        },alive);
      }catch(e){
        if(alive())error=e.message||'Couldn’t compare the selected maps. Try again.';
      }finally{
        if(alive()){
          busy=false;progress.textContent=error;
          display();
        }
      }
    }
    function source(online){
      remote=online;form.hidden=!online||!db.connected;
      el('#pp-intro').textContent=online?'Search ranked osu! maps near your level, including songs you haven’t installed. Pick an accuracy you can repeat.':
        'Compare installed difficulties near your level using the offline calculator.';
      for(const button of area.querySelectorAll('.pp-source button')){
        const active=(button.dataset.pp==='online')===online;
        button.classList.toggle('active',active);button.setAttribute('aria-pressed',String(active));
      }
      calculate();
    }
    form.addEventListener('submit',event=>{event.preventDefault();event.stopPropagation();calculate()});
    area.addEventListener('change',event=>{
      limit=8;
      if(['pp-mod','pp-scoring'].includes(event.target.id))calculate();
      else if(['pp-acc','pp-filter'].includes(event.target.id))display();
    });
    area.addEventListener('click',event=>{
      const key=event.target.closest('[data-pp]')?.dataset.pp;
      if(key==='more'){limit+=8;display()}
      else if(key==='online'||key==='local')source(key==='online');
      else if(key==='page'||key==='batch')calculate(key);
    });
    source(true);
  }
  return {view,attach,measure,inputs,weighted,delta,rank,profile,catalogState,catalogPage,catalogBatch};
})();
function ppView(){return Gain.view()}
function attachPP(){Gain.attach()}
