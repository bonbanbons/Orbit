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
for (const file of ['model.js', 'pp.js', 'app.js']) {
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
