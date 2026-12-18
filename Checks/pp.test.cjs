// Offline checks for the exact bundled rosu-pp-js engine and the desktop recommendation logic.
const fs=require('node:fs');
const path=require('node:path');
const assert=require('node:assert/strict');
const web=path.resolve(__dirname,'../Tracker/Web');
const read=file=>fs.readFileSync(path.join(web,file),'utf8');
const Gain=Function(read('model.js')+'\n'+read('pp.js')+'\nreturn Gain')();
function close(a,b){assert.ok(Math.abs(a-b)<1e-7,a+' != '+b)}
const before=new Map([[1,100],[2,80],[3,60]]);
close(Gain.weighted(before),100+80*.95+60*.95**2);
close(Gain.delta(before,1,75),0);
close(Gain.delta(before,2,125),125+100*.95+60*.95**2-Gain.weighted(before));
close(Gain.delta(before,4,105),105+100*.95+80*.95**2+60*.95**3-Gain.weighted(before));
assert.equal(Gain.delta(new Map(),1,100),null);
const chart={id:1,creator:'Example',title:'Offline fixture',hash:'a'.repeat(32),stars:4.4,objects:200,ranked:true};
const maps=[chart,{...chart,id:2,hash:'b'.repeat(32),ranked:false},{...chart,id:3,hash:'c'.repeat(32),ranked:null},
 {...chart,id:4,hash:'d'.repeat(32),ranked:true},{...chart,id:5,hash:'e'.repeat(32),creator:'Orbit'}];
const lookup=Object.fromEntries(maps.map(m=>[m.hash,m]));
const play={hash:chart.hash,pp:25,accuracy:94,combo:120,misses:2,source:'lazer',passed:true,rate:1,mods:[]};
const records=[play,{...play,pp:40},{...play,pp:57,passed:false},{...play,hash:maps[1].hash,pp:200}];
const goal=Gain.profile(records,lookup);
const {verified,selected}=Gain.inputs(records,lookup,goal,'NM');
assert.deepEqual([...selected].map(m=>m.id).sort(),[1,4]);
assert.deepEqual([...verified.entries()],[[1,40]]);
const data={scores:verified,rows:[...selected].map(m=>({map:m,history:m===chart?[play]:[],goals:[10,20,30,40,50,60,70],stars:m.stars}))};
assert.deepEqual(Gain.rank(data,{target:95,filter:'all'}).map(m=>m.map.id),[4]);
assert.deepEqual(Gain.rank(data,{target:98,filter:'replay'}).map(m=>m.map.id),[1]);
assert.deepEqual(Gain.rank(data,{target:98,filter:'new'}).map(m=>m.map.id),[4]);
assert.equal(Gain.rank({...data,rows:[{...data.rows[0],map:maps[2]}]},{target:98,filter:'all'})[0].gain,null);
(async()=>{
 const rosu=await import('../Tracker/Web/rosu_pp_js.js');
 rosu.initSync({module:fs.readFileSync(path.join(web,'rosu_pp_js_bg.wasm'))});
 const map='osu file format v14\n[General]\nMode:0\n[Metadata]\nTitle:Demo\n[Difficulty]\nHPDrainRate:5\nCircleSize:4\nOverallDifficulty:7\nApproachRate:8\nSliderMultiplier:1.4\nSliderTickRate:1\n[TimingPoints]\n0,400,4,2,0,100,1,0\n[HitObjects]\n'+Array.from({length:200},(_,i)=>[80+i*41%340,60+i*24%250,1000+i*174,i%13?1:2,0,i%13?'0:0:0:0:':'L|180:220,1,35'].join(',')).join('\n');
 for(const lazer of [true,false])for(const mod of ['NM','HD','HR']){
    const r=Gain.measure(rosu,new TextEncoder().encode(map),[play],{lazer,mod});
    assert.ok(r.combo>200&&r.stars>0&&r.goals[6]>r.goals[0]&&r.existing>0);
    const m=new rosu.Beatmap(map),p=new rosu.Performance({mods:mod==='NM'?0:mod,lazer});
    const direct=p.calculate(m);
    close(direct.pp,r.goals[6]);
    direct.free();p.free();m.free();
 }
 const remote=id=>({...chart,id,objects:0,mode:0,setId:id,hash:id.toString(16).padStart(32,'0')});
 const calls=[],criteria={stars:4.4,sort:'favourites',query:'Demo',focus:''};
 const online=Gain.catalogState({scores:new Map(verified),prior:new Map([[1,[play]]]),rows:[]},criteria);
 async function mock(route,body,blob){
   calls.push(route);
   if(route==='catalog'){
     assert.deepEqual(body,{...criteria,cursor:online.cursor||''});
     if(body.cursor){
       assert.equal(body.cursor,'page-two');
       return {maps:[remote(10),remote(19)],total:16,cursor:null};
     }
     return {maps:[{...chart,mode:0},...Array.from({length:7},(_,i)=>remote(i+10)),
                   {...remote(18),mode:2},{...remote(17),ranked:false}],total:16,cursor:'page-two'};
   }
   assert.equal(blob,true);
   return new Blob([map]);
 }
 await Gain.catalogPage(online,lookup,mock);
 assert.equal(online.queue.length,8);
 const scenario={lazer:true,mod:'NM'},check=()=>Gain.catalogBatch(online,{stars:0},scenario,rosu,()=>{},()=>true,mock);
 await check();
 assert.equal(online.rows.length,6);
 assert.equal(online.checked,6);
 assert.deepEqual(calls,['catalog',...Array.from({length:6},(_,i)=>'catalog-chart/'+(10+i))]);
 assert.ok(online.rows.every(row=>row.combo>0&&row.goals[6]>0&&!lookup[row.map.hash]));
 assert.ok(Gain.rank(online,{target:100,filter:'new'}).every(row=>row.gain>0));
 await check();
 assert.equal(online.queue.length,0);
 assert.equal(calls.at(-1),'chart/'+chart.hash);
 await Gain.catalogPage(online,lookup,mock);
 assert.equal(online.page,2);
 assert.equal(online.cursor,null);
 assert.deepEqual(online.queue.map(m=>m.id),[19]);
 await assert.rejects(Gain.catalogBatch(online,goal,scenario,rosu,()=>{},()=>true,async()=>{throw new Error('cooldown')}),/cooldown/);
 assert.equal(online.queue.length,1);
 await Gain.catalogBatch(online,goal,scenario,rosu,()=>{},()=>false,mock);
 assert.equal(online.queue.length,1);
 await check();
 assert.equal(online.checked,9);
 console.log('PASS offline rosu-pp charts, stable/lazer FC targets, ranking status, profile weighting, personal best replacement and filters');
 console.log('PASS online catalog, six-chart batches, checksum cache lookup, ranked and mode filters, cursor paging, deduplication, cancellation and cooldown');
})().catch(e=>{console.error(e);process.exitCode=1});
