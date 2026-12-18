// Run Orbit's embedded dashboard with startup suspended at the first local state read.
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const assert = require('node:assert/strict');
const view = { querySelector: () => view, addEventListener() {} };
const context = vm.createContext({
  URL, location: { href: 'http://localhost/' }, document: view,
  setInterval() {}, fetch: () => new Promise(() => {})
});
for (const file of ['model.js', 'coaching.js', 'pp.js', 'replays.js', 'app.js']) {
  const source = fs.readFileSync(path.join(__dirname, '../Tracker/Web', file), 'utf8');
  vm.runInContext(source, context, { filename: file });
}
function chart(metric, values) {
  context.testMetric = metric;
  context.testValues = values;
  return vm.runInContext(`
    metric = testMetric;
    range = testValues.map(value => ({accuracy:value, pp:value, date:'2026-01-01'}));
    account = { rankHistory:testValues };
    drawGraph();
  `, context);
}
const single = chart('Accuracy', [100]);
assert.match(single, /id="spot"/);
assert.doesNotMatch(single, /<polyline|<path|101%/);
assert.match(single, /Latest value 100.00%/);
assert.match(chart('Accuracy', [100, 95.5, 90.7]), /<span>100%<\/span>/);
assert.doesNotMatch(chart('Accuracy', [98.6, 99.7]), /10[1-9]%/);
const sparse = chart('pp', [null, 60, null, 45]);
assert.match(sparse, /#1<\/span>/);
assert.match(sparse, /#3<\/span>/);
assert.match(sparse, /2 measured/);
assert.match(chart('pp', [null]), /Sync an account/);
chart('Global rank', [55, 20]);
assert.ok(vm.runInContext('graph[1].point[1] < graph[0].point[1]', context));
const focus = vm.runInContext(`
  focus = {skill:'Rhythm',notes:50,clean:30,samples:1};
  practiceCard();
`, context);
assert.match(focus, /20 of 50/);
assert.match(focus, /1 replay</);
assert.match(focus, /data-do="train" data-val="Rhythm"/);
console.log('PASS one-score chart, accuracy bounds, sparse pp, ranking direction and practice evidence');
const result = vm.runInContext(`
  db={connected:true,maps:{chart:{hasChart:false}},replayCache:{
    limitMiB:0,autoDownload:false,usedBytes:0,freeBytes:500000000,replayCount:0,chartCount:0,reserveBytes:268435456
  }};
  account={id:5};
  const sample={id:42,userId:5,key:'demo',hash:'chart',onlineReplay:true,hasFile:true,mods:[],
    analysis:{matched:70,considered:90,bySkill:{
      Rhythm:{notes:30,clean:13,lost:3,offTarget:1},
      Timing:{notes:60,clean:57,lost:1,offTarget:0}
    }}};
  const summary=replaySummary(sample);
  const evicted=replaySummary({...sample,hasFile:false});
  const storageForm=replaySettings();
  const label=replayLabel(sample);
  db.maps.chart.hasChart=true;
  const restored=canWatch(sample);
  account={id:6};
  ({summary,evicted,settings:storageForm,label,restored,other:canFetch(sample)});
`, context);
assert.equal(result.label,'Summary');
assert.ok(result.restored && !result.other);
assert.match(result.summary,/Get chart and watch/);
assert.match(result.evicted,/Download and watch/);
assert.match(result.summary,/Train rhythm/);
assert.match(result.settings,/analyzed in memory only/);
assert.doesNotMatch(result.settings,/undefined|NaN/);
console.log('PASS storage display, unavailable chart, skill summary and replay access by player');
const folders=vm.runInContext(`
  db={plays:[],autoSync:true,stable:'D:/Games/osu!',lazer:'C:/Library & Replays/osu',stableOverride:'D:/Games/osu!'};
  const auto=settings();
  db.autoSync=false;db.stable=null;
  ({auto,paused:settings()});
`,context);
assert.match(folders.auto,/id="auto-sync" checked/);
assert.match(folders.auto,/Library &amp; Replays/);
assert.match(folders.auto,/data-do="unpin" data-val="stable"/);
assert.doesNotMatch(folders.auto,/data-do="unpin" data-val="lazer"/);
assert.equal(folders.auto.match(/data-do="browse"/g).length,2);
assert.match(folders.paused,/Automatic sync is off/);
assert.match(folders.paused,/Unavailable/);
console.log('PASS automatic sync settings, escaping, per-client overrides and offline folders');

const levelsTest=vm.runInContext(`(()=>{
  const maps={a:{stars:4},b:{stars:4.1},c:{stars:3.9},d:{stars:8,creator:'Orbit'}};
  const rows=['a','b','c','d'].map(hash=>({hash,passed:true,accuracy:99,mods:[],rate:1,misses:0}));
  const estimate=(data,profile)=>starAdvice(data,maps,profile);
  const risk=rows.map(p=>({...p,analysis:{version:2,considered:100,matched:94,comboRisks:6}}));
  return {
    none:estimate([]),newUser:estimate([],{pp:0}),calculated:estimate([],{pp:4200}),
    ready:estimate([...rows,...rows],{pp:4200,recommendedDifficulty:5.5}),
    modded:estimate(rows.map(p=>({...p,mods:['HR']}))),
    failed:estimate(rows.map(p=>({...p,passed:false}))),risk:estimate(risk),
    legacy:estimate(risk.map(p=>({...p,analysis:{...p.analysis,version:0}}))),
    uncertain:estimate(risk.map(p=>({...p,analysis:{...p.analysis,hitCountsMatch:false}})))
  };
})()`,context);
assert.equal(levelsTest.none.official,null);
assert.equal(levelsTest.newUser.official,1);
assert.equal(levelsTest.calculated.official,.195*4200**.4);
assert.equal(levelsTest.ready.official,5.5);
assert.equal(levelsTest.ready.fromApi,true);
assert.equal(levelsTest.ready.charts,3);
assert.equal(levelsTest.ready.orbit,4.2);
assert.equal(levelsTest.modded.orbit,null);
assert.equal(levelsTest.failed.orbit,3.65);
assert.equal(levelsTest.risk.orbit,3.85);
assert.equal(levelsTest.uncertain.risks,null);
assert.equal(levelsTest.legacy.risks,null);
console.log('PASS osu! search and pp fallback, clear consistency, duplicate plays, exclusions and combo evidence');

const describe = hit => {
  context.hit = hit;
  return vm.runInContext('describeHit(hit,{window:31.5})',context);
};
assert.equal(describe({tap:0,reason:'centered'}).timing,'On time');
const early = describe({tap:-41,reason:'early',judgement:'Ok'});
assert.equal(early.margin,'9.5 ms outside Great');
assert.match(early.cue,/9.5 ms later.*keeps combo/);
const missed = describe({reason:'off-target',aim:'overshoot',tap:10,edge:-6});
assert.match(missed.cue,/beyond the target/);
assert.equal(missed.edge,'6.0 px outside circle');
assert.equal(missed.margin,'21.5 ms inside Great');
assert.equal(describe({reason:'no-press'}).margin,'No timing estimate');
assert.match(describe({reason:'slider-release',riskTime:96500,checkpoint:'repeat'}).cue,/repeat at 1:36.500/);
console.log('PASS hit review, exact timing, accuracy versus breaks, aim and slider releases');
const checkReview=vm.runInContext(`(()=>{
 const stream=Array.from({length:12},(_,i)=>({
    run:12,runIndex:i+1,kind:'Streams',reason:i===4?'late':'centered',tap:i*5,
    input:{side:i%2?'left':'right',extra:i===5?2:0,rapid:i===5?1:0},
    motion:{runKind:'slowing',runDriftMs:33,cadenceMs:5,firstError:5}
 }));
 return {summary:movementSummary(stream),filters:reviewFilters(stream),
    detail:instantDetail(stream[5],5,stream),cue:describeHit(stream[4],{window:19.5}).cue};
})()`,context);
assert.match(checkReview.summary,/1 slowing/);
assert.match(checkReview.detail,/\+2 extra.*1 rapid/);
assert.match(checkReview.detail,/Note 6 of 12 .*33.0 ms later/);
assert.match(checkReview.cue,/fell behind/);
assert.equal(checkReview.filters.find(f=>f[0]==='extras')[1],'Extra presses (1)');
assert.match(describe({reason:'no-press',input:{held:true}}).cue,/Lift the previous/);
assert.match(describe({reason:'off-target',motion:{pathKind:'pass-through'}}).cue,/crossed the circle/);
assert.match(describe({reason:'off-target',motion:{pathKind:'late-arrival'}}).cue,/Start the jump sooner/);
console.log('PASS cursor crossings, held taps, stream drift, extras and review groups');
