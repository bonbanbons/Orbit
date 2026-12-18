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
for (const file of ['model.js', 'pp.js', 'replays.js', 'app.js']) {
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
