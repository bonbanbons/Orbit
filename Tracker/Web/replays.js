'use strict';

const canWatch=p=>!!p.hasFile&&model(p).hasChart!==false;
const canFetch=p=>!!(account&&db.connected&&p.onlineReplay&&p.id>0&&p.userId===account.id);
function replayLabel(p){
 if(p.analysis)return canWatch(p)?'Analyzed':'Summary';
 return p.hasFile?'Saved':p.onlineReplay?'Online':'Score only';
}
function replayFocus(p){
 // One play can highlight a troublesome pattern, even before the multi-play priority has evidence.
 return skillProfile([p]).filter(s=>s.notes>0)
   .sort((a,b)=>practiceWeight(b)-practiceWeight(a)||b.notes-a.notes)[0];
}
function replaySummary(p){
 const stats=p.analysis;
 const values=skillProfile([p]);
 const target=replayFocus(p);
 const review=canFetch(p)?btn('fetch',p.hasFile?'Get chart and watch':'Download and watch','cloud-download','primary','data-val="'+p.key+'"'):btn('import','Import files','upload','secondary');
 return `<section class="card pad saved-review">
  <div><h2>Saved analysis</h2>
  <p>${fmt(stats.matched)} of ${fmt(stats.considered)} targets matched a press. ${stats.ur==null?'':'Unstable rate was '+fmt(stats.ur,1)+'.'}
  ${target?esc(advice[target.skill]):'This sample is too short for a reliable skill breakdown.'}</p>
  ${target?btn('train','Train '+target.skill.toLowerCase(),'crosshair','secondary','data-val="'+target.skill+'" data-play="'+p.key+'"'):''}
  <div class="restore-replay"><p class="caption">${canFetch(p)?'The playback files are no longer cached. Download them again while osu! still offers this replay.':'To watch the cursor, import the original replay and matching beatmap.'}</p>${review}</div>
  </div><div><h2>Pattern estimates</h2>${skillList(values,target?.skill)}</div>
 </section>`;
}

function replayActions(){
 const q=db.replayStatus;
 if(!account||!db.connected||!q)return '';
 const n=q.pending;
 const headline=q.running?'Analyzing public replays':n?fmt(n)+(n===1?' replay needs analysis':' replays need analysis'):'Replay analysis';
 const line=q.running?fmt(q.done)+' of '+fmt(q.total)+' checked, '+fmt(q.analyzed)+' analyzed'+(q.failed?', '+fmt(q.failed)+' unavailable':''):
   q.message||(n?'Orbit checks your cursor and taps against the matching beatmap.':'Sync scores to check for more public replays.');
 return `<div class="replay-queue row spread">
   <div class="queue-text"><h2>${headline}</h2><p role="status">${esc(line)}</p>
    ${q.running?`<progress aria-label="Replays checked" max="${q.total}" value="${q.done}"></progress>`:''}
   </div>
   <div class="row queue-actions">
    ${btn('nav','Storage','settings-2','plain more','data-val="settings"')}
    ${q.running?btn('stop-replays','Stop','', 'secondary'):n?btn('download-replays','Download and analyze','cloud-download','primary'):''}
   </div></div>`;
}
function byteSize(n){
 if(n==null)return 'Unknown';
 if(n===0)return '0 MiB';
 if(n<1024)return fmt(n)+' B';
 const unit=n>=2**30?3:n>=2**20?2:1;
 const size=n/1024**unit;
 return fmt(size,size<10||unit===3?1:0)+' '+['B','KiB','MiB','GiB'][unit];
}
function cacheUsage(c){
 const capacity=c.limitMiB*2**20;
 return `<div class="row spread storage-totals">
   <strong>${byteSize(c.usedBytes)}${capacity?' of '+byteSize(capacity):' stored'}</strong>
   <span>${c.freeBytes==null?'Free space unknown':byteSize(c.freeBytes)+' free on drive'}</span></div>
   ${capacity?`<meter aria-label="Download cache used" min="0" max="${capacity}" value="${Math.min(capacity,c.usedBytes)}"></meter>`:''}
   <p class="caption">${fmt(c.replayCount)} ${c.replayCount===1?'replay':'replays'} and ${fmt(c.chartCount)} ${c.chartCount===1?'beatmap':'beatmaps'}. ${capacity?'Least recently used files are removed first.':'New downloads are analyzed in memory only.'}</p>
   ${c.usedBytes>capacity?'<p class="note">Some files are still in use. Try clearing the cache again after closing other apps.</p>':''}
   ${c.freeBytes!=null&&c.freeBytes<c.reserveBytes?'<p class="note">Low disk space. Orbit will analyze replays without saving new playback files.</p>':''}`;
}
function replaySettings(){
 const c=db.replayCache;
 if(!c)return '';
 return `<section class="card pad storage" id="replay-storage">
   <div class="row spread"><h2>Replay downloads</h2>${btn('cache-clear','Clear cache','','secondary small',c.usedBytes?'':'disabled')}</div>
   <div id="cache-usage">${cacheUsage(c)}</div>
   <form id="replay-settings">
    <label class="local-toggle"><input type="checkbox" name="auto" id="auto-replays" ${c.autoDownload?'checked':''}>Download and analyze new public replays when I sync</label>
    <div class="row storage-controls">
     <label for="cache-limit">Cache limit (MiB)</label>
     <input type="number" id="cache-limit" name="limit" required min="0" max="32768" step="1" inputmode="numeric" value="${c.limitMiB}" aria-describedby="cache-hint">
     <button class="btn secondary" type="submit">Save settings</button>
    </div>
    <p id="cache-hint" class="caption">Choose 16 to 32,768 MiB, or 0 to clear the cache and keep only analysis. Orbit leaves ${byteSize(c.reserveBytes)} free before saving downloads. Your local files, imports and skill history stay separate.</p>
   </form>
  </section>`;
}
function showClearCache(){
 const c=db.replayCache;
 popup('Clear replay cache?',`<p>Remove ${byteSize(c.usedBytes)} of downloaded replays and beatmaps from Orbit? This stops any current downloads.</p>
   <p>Scores, skill analysis, imports and original osu! files stay on your PC. You can download a replay again if osu! still has it.</p>
   <div class="row confirm-storage">${btn('close','Cancel','','secondary')}${btn('confirm-cache-clear','Clear cache','','secondary danger')}</div>`);
}
let replayTimer;
let refreshOverview=false;
document.addEventListener('focusout',()=>{
 if(!refreshOverview)return;
 setTimeout(()=>{
   if(refreshOverview&&page==='overview'&&!modal.open&&!loading&&document.activeElement===document.body)render();
 },0);
});
function watchDownloads(){
 clearTimeout(replayTimer);
 if(!db?.replayStatus?.running||closed)return;
 replayTimer=setTimeout(pollDownloads,2000);
}
function updateQueue(){
 const bar=$('#download-status');
 if(bar)bar.innerHTML=replayActions();
 if(!db.replayStatus.running)$('.download-link')?.remove();
}
async function pollDownloads(){
 if(loading||document.hidden){watchDownloads();return}
 const initial=db;
 try{
   const q=await request('replay-status');
   if(db!==initial||loading)return;
   const old=db.replayStatus;
   if(old.revision!==q.revision){
     const fresh=await request('state');
     if(db!==initial||loading||db.replayStatus!==old)return;
     db=fresh;compute();
     if(page==='settings'&&$('#cache-usage')){
       $('#cache-usage').innerHTML=cacheUsage(db.replayCache);
       $('[data-do="cache-clear"]').disabled=!db.replayCache.usedBytes;
     }
     if(!modal.open){
       if(page==='plays'&&!detail&&$('#results')&&!$('#results').contains(document.activeElement))$('#results').innerHTML=playResults();
       if(page==='plays'&&detail&&!$('#field')&&selected()?.analysis&&!$('.saved-review'))render();
       if(page==='overview'){
         const active=document.activeElement;
         if(active===$('#content')||!$('#content').contains(active))render();
         else refreshOverview=true;
       }
     }
   }else db.replayStatus=q;
   if(old.done!==q.done||old.running!==q.running||old.total!==q.total||!db.replayStatus.running)updateQueue();
   if(!q.running&&q.message)notice(q.message);
 }catch{ /* A busy local service may miss a poll. The queue owns its progress. */ }
 finally{watchDownloads()}
}
async function controlDownloads(start){
 try{
   db.replayStatus=await request(start?'replay-start':'replay-stop',{});
   if(!start)await load();
   updateQueue();watchDownloads();
   const control=$('#download-status .queue-actions .btn:not(.more)');
   control?.focus({preventScroll:true});
 }catch(e){notice(e.message,true)}
}
async function saveReplaySettings(form){
 const limitMiB=Number(form.limit),autoDownload=form.auto==='on';
 if(limitMiB!==0&&(!Number.isInteger(limitMiB)||limitMiB<16||limitMiB>32768)){
   notice('Enter 0 or a whole number between 16 and 32,768 MiB.',true);
   $('#cache-limit').focus();return;
 }
 await run('Updating replay settings…',async()=>{
   await request('replay-settings',{limitMiB,autoDownload});await load();
   notice('Replay settings saved.');$('#cache-limit')?.focus({preventScroll:true});
 });
}
