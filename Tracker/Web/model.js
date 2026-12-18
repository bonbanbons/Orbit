'use strict';
const skillNames=['Timing','Jumps','Rhythm','Sliders','Bursts','Streams'];
const icons={Timing:'timer',Jumps:'mouse-pointer-2',Sliders:'waves',Rhythm:'audio-lines',Bursts:'zap',Streams:'activity'};
const advice={
  Timing:'Tap to the beat and keep the cursor movement relaxed. Check whether your average offset moves closer to zero.',
  Jumps:'Land the cursor before tapping. Hold the tempo steady and increase the distance after two clean passes.',
  Rhythm:'Count the subdivisions through each pause. Listen for the next accent before starting another group.',
  Sliders:'Tap the slider head on time and follow it to the end. Check the slider heads separately from your combo.',
  Bursts:'Alternate through short runs. Keep the last tap as controlled as the first before increasing speed.',
  Streams:'Start at a steady, comfortable tempo. Look for late taps near the end of each run before raising the BPM.'
};
const patternText={Timing:'steady notes',Jumps:'large jumps',Sliders:'slider heads',Rhythm:'rhythm changes',Bursts:'short fast runs',Streams:'sustained fast runs'};
const tags={Timing:'expression/simple',Jumps:'skillset/jumps',Sliders:'tech/slider tech',Rhythm:'tech/finger control',Bursts:'streams/bursts',Streams:'skillset/streams'};
const mean=a=>a.length?a.reduce((acc,x)=>acc+x,0)/a.length:null;
const median=a=>a.length?[...a].sort((a,b)=>a-b)[Math.floor(a.length/2)]:null;
const clamp=(x,min,max)=>Math.max(min,Math.min(max,x));
const measured=p=>p.analysis&&p.analysis.matched>=8;
const assisted=p=>p.mods.some(x=>['AT','RX','AP','CN','TP'].includes(x));
const practiceWeight=s=>(s.notes-s.clean+.4*(s.lost+(s.sliderRelease||0)))/(s.notes+60);
const modText=p=>(p.mods.length?p.mods.join(' '):'NM')+(p.rate!==1?' '+Number(p.rate.toFixed(2))+'×':'');
function skillProfile(plays){
    return skillNames.map(skill=>{
        const sum={skill,notes:0,clean:0,lost:0,offTarget:0,sliderRelease:0,early:0,late:0,noPress:0,comboRisks:0,samples:0};
        for(const p of plays){
            if(!measured(p)||assisted(p))continue;
            const item=p.analysis.bySkill[skill];
            if(!item)continue;
            for(const k of ['notes','clean','lost','offTarget','sliderRelease','early','late','noPress','comboRisks',
                'extraPresses','extraTargets','rapidPresses','heldInputs','repeatedSide','jumpPaths','passThrough','lateArrival','runs','rushing','slowing'])
                sum[k]=(sum[k]||0)+(item[k]||0);
            sum.samples++;
        }
        sum.rate=sum.notes?sum.clean/sum.notes*100:null;
        // Avoid prioritizing a single incidental run over recurring errors.
        sum.weight=sum.notes>=24 && sum.samples>=2 ? practiceWeight(sum):0;
        return sum;
    });
}
function priorities(plays){
    const skills=skillProfile(plays);
    const focus=[...skills].sort((a,b)=>b.weight-a.weight||b.notes-a.notes)[0];
    return {skills,focus};
}
function assess(plays,maps){
    const groups=new Map(),byHash={};
    for(const p of plays){
        if(assisted(p)||p.custom||p.mods.some(m=>!['CL','HD','HR','DT','NC','HT','DC','EZ','FL','SD','PF','NM','NF'].includes(m)))continue;
        const key=p.hash+'|'+[...p.mods].sort().join(',')+'|'+p.rate;
        if(!groups.has(key))groups.set(key,[]);
        const list=groups.get(key);
        if(list.length<5&&!list.some(s=>s.key===p.key||s.id>0&&s.id===p.id||Math.abs(Date.parse(s.date)-Date.parse(p.date))<1500))list.push(p);
    }
    for(const list of groups.values()){
        const p=list[0],m=maps[p.hash];if(!m)continue;
        const good=list.filter(s=>s.passed && s.accuracy>=98 && s.misses===0 && (s.perfect || m.maxCombo<=0 || s.combo>=m.maxCombo));
        const mastered=good.length>=2;
        let suggestion=null;
        if(mastered&&!p.mods.some(x=>x!=='CL'&&x!=='NM')){
            if(m.ar<=8.5 && m.od<=7.5 && m.cs<=4.2)
                suggestion=['HR','Hard Rock tightens the timing window and shrinks circles. Try one run to test precision.'];
            else if(m.bpm>0&&m.bpm<=125&&m.ar<=9&&m.od<=8)
                suggestion=['DT','Double Time raises this map to '+Math.round(m.bpm*1.5)+' BPM. Test shorter sections at a lower custom rate first.'];
            else suggestion=['HD','Hidden fades the circles early. Try reading the same pattern with fewer visual cues.'];
        }else if(mastered)suggestion=['NM','Keep this result as a benchmark and test the same pattern on a new map without mods.'];
        const item={p,mastered,good:good.length,total:list.length,suggestion};
        if(!byHash[p.hash]||item.good>byHash[p.hash].good || item.mastered&&item.suggestion[0]!=='NM'&&byHash[p.hash].suggestion?.[0]==='NM')byHash[p.hash]=item;
    }
    return byHash;
}
// Compare timing in beat subdivisions. A repeated pattern on different speed mods
// should have the same shape even when its real-time gaps are different.
function practicePattern(evidence,maps,skill,tempo){
    const recent=evidence.filter(p=>p.analysis.version>=2).slice(0,30);
    if(!recent.length)return null;
    const observations=recent.map(p=>({sample:p.analysis.bySkill[skill],bpm:maps[p.hash]?.bpm*p.rate||tempo}));
    const total=field=>observations.reduce((n,x)=>n+(x.sample[field]||0),0);
    const issues=['sliderRelease','offTarget','noPress','early','late'];
    // Extra presses can be deliberate. Treat a recurring cluster as practice
    // evidence only when there are no more urgent accuracy errors to train.
    if(!issues.some(k=>total(k))&&total('extraTargets')>=3)issues.push('extraTargets');
    const issue=issues.sort((a,b)=>total(b)-total(a))[0],count=total(issue);
    if(!count)return null;
    // Use one geometry sample per replay. Avoid a long stream overwhelming short attempts.
    const rows=observations.filter(x=>x.sample[issue]>0);
    const label={sliderRelease:'showed a possible early release',offTarget:'had a nearby off-target tap',extraTargets:'had extra presses nearby',
        noPress:'had no matched press',early:count===1?'was early':'were early',late:count===1?'was late':'were late'}[issue];
    const names={Timing:'steady notes',Jumps:'jumps',Sliders:'sliders',Rhythm:'rhythm changes',
        Bursts:'notes in bursts',Streams:'notes in streams'};
    const reason=count+' of '+total('notes')+' '+names[skill]+' '+label+
        (recent.length===1?' in one replay.':' across '+recent.length+' replays.');
    const aim=['overshoot','undershoot'].find(k=>total(k)>count/2&&total(k)>=3);
    const cue=issue==='noPress'&&total('heldInputs')>count/2?practiceCue('held'):
        issue==='offTarget'&&total('passThrough')>count/2?practiceCue('pass-through'):
        issue==='offTarget'&&total('lateArrival')>count/2?practiceCue('late-arrival'):
        issue==='late'&&total('slowing')>total('runs')/2?practiceCue('slowing'):
        issue==='early'&&total('rushing')>total('runs')/2?practiceCue('rushing'):practiceCue(issue,aim);
    return {...patternGeometry(rows,skill),issue,reason,cue,count};
}
function patternGeometry(rows,skill){
    const observed=field=>median(rows.map(x=>x.sample[field]).filter(n=>Number.isFinite(n)&&n>0));
    const slots=(field,otherwise)=>median(rows.map(({sample,bpm})=>sample[field]*bpm/15000)
        .filter(n=>Number.isFinite(n)&&n>0))??otherwise;
    const angles=rows.map(x=>x.sample.heading).filter(Number.isFinite).map(t=>t*Math.PI/180);
    const dx=mean(angles.map(Math.cos)),dy=mean(angles.map(Math.sin));
    // Opposite headings cancel, including the wrap at 360 degrees.
    const heading=angles.length&&Math.hypot(dx,dy)>=.5?(Math.round(Math.atan2(dy,dx)*180/Math.PI)+360)%360:null;
    const turn=median(rows.map(x=>x.sample.angle).filter(Number.isFinite))??65;
    const fast=skill==='Bursts'||skill==='Streams';
    const run=skill==='Streams'?clamp(Math.round(observed('run')||15),10,25):
        clamp(Math.round(observed('run')||5),5,9);
    const accent=clamp(Math.round(observed('runIndex')||run),1,run);
    const gap=clamp(Math.round(slots('gap',skill==='Rhythm'?2:4)),skill==='Rhythm'?1:2,6);
    let prior=clamp(Math.round(slots('previousGap',4)),1,6);
    if(skill==='Rhythm'&&Math.min(prior,gap)>.65*Math.max(prior,gap))prior=gap<=2?4:2;
    const spacing=observed('spacing');
    const step=fast?clamp(Math.round(spacing||32),25,56):clamp(Math.round(spacing||95),60,133);
    const hold=clamp(Math.round(slots('sliderMs',4)),2,12);
    const pattern={heading,turn:clamp(Math.round(turn),0,180),step,run,accent,prior,gap,hold};
    return {pattern,spacing,missBy:observed('missBy'),aimBy:observed('aimBy')};
}
function practiceCue(issue,aim){
    if(issue==='offTarget'){
        if(aim==='overshoot')return 'Try braking a little sooner. Keep the cursor over the center of the next jump as you tap.';
        if(aim==='undershoot')return 'Finish the last part of the movement before tapping. Keep the jump distance steady between attempts.';
    }
    return {
        held:'Lift the previous key before tapping again, or use the opposite key for the next note.',
        extraTargets:'Count one tap per circle. Start slowly and check for any extra presses between accents.',
        'pass-through':'Your cursor crossed the circle before the tap. Try stopping on the target until you hear the hit.',
        'late-arrival':'Your tap came before the cursor reached the circle. Start the jump sooner and land before pressing.',
        slowing:'Your taps fell behind during the run. Slow down until the last few taps feel as even as the first.',
        rushing:'Your taps got ahead of the beat. Count the last group out loud and avoid squeezing the gaps.',
        sliderRelease:'Hold the key down through each slider. Follow the path until you hear the end sound.',
        offTarget:'Settle the cursor on the circle before you tap. Keep the distance steady for both clears.',
        noPress:'Keep tapping through each group and release fully between presses. Check the gaps again after your next clear.',
        early:'Listen for the accented note and hold back the next tap. Check whether your early taps decrease.',
        late:'Prepare the next movement before the accent. Tap with the beat and check whether your late taps decrease.'
    }[issue];
}

function inputIssue(hit){
    if(hit.input?.held)return 'held';
    if(hit.reason==='off-target'&&['pass-through','late-arrival'].includes(hit.motion?.pathKind))return hit.motion.pathKind;
    if(hit.reason==='centered'&&hit.input?.extra>0)return 'extraTargets';
    if(hit.reason==='late'&&hit.motion?.runKind==='slowing')return 'slowing';
    if(hit.reason==='early'&&hit.motion?.runKind==='rushing')return 'rushing';
    return ({'slider-release':'sliderRelease','off-target':'offTarget','no-press':'noPress'})[hit.reason]||hit.reason;
}
function drillFromHit(play,maps,hit){
    const d=targets([play],maps,hit.kind);
    if(assisted(play))return d;
    const bpm=maps[play.hash]?.bpm*play.rate||d.base;
    const {pattern,spacing}=patternGeometry([{sample:hit,bpm}],hit.kind);
    const fast=hit.kind==='Bursts'||hit.kind==='Streams';
    const issue=inputIssue(hit);
    const label={sliderRelease:'possible early slider release',offTarget:'off-target tap',noPress:'unmatched target',
        early:'early tap',late:'late tap',held:'held input',extraTargets:'extra input',slowing:'slowing run',rushing:'rushed run',
        'pass-through':'jump past the circle','late-arrival':'late cursor arrival'}[issue]||'selected target';
    const t=Math.floor(hit.t/1000);
    const stamp=Math.floor(t/60)+':'+String(t%60).padStart(2,'0');
    // The first note of a run may be preceded by a long rest. Preserve the
    // player's fast subdivision rather than deriving BPM from that rest.
    const base=fast?(hit.runIndex>1&&hit.gap>0&&hit.gap<=156?15000/hit.gap:d.base):bpm;
    if(['held','extraTargets','slowing','rushing','late-arrival','pass-through'].includes(issue))d.factor=Math.min(d.factor,.9);
    d.base=Math.round(base);
    d.bpm=clamp(Math.round(base*d.factor),70,240);
    if(hit.kind==='Jumps'&&spacing)d.spacing=clamp(Math.round(spacing*d.factor),155,280);
    if(hit.kind==='Rhythm')d.pulse=[pattern.gap,pattern.prior].every(x=>x===2||x===4);
    d.pattern=pattern;
    d.reason='Built around the '+label+' at '+stamp+' in this replay.';
    d.cue=practiceCue(issue,hit.aim)||advice[hit.kind];
    return d;
}
function drillPlan(d){
    const p=d.pattern;
    if(!p)return '';
    const duration=slots=>Math.round(15000*slots/d.bpm)+' ms';
    if(d.skill==='Sliders')return 'Hold each Focus slider for about '+duration(p.hold)+
        (p.hold>=4&&p.hold%2===0?' and follow the reversals.':'.');
    if(d.skill==='Streams'||d.skill==='Bursts')
        return 'Focus repeats '+p.run+'-note runs with '+duration(1)+' between taps and an accent on note '+p.accent+'.';
    if(d.skill==='Rhythm'){
        const pair=[p.prior,p.gap].every(x=>x===2||x===4);
        const [prior,gap]=d.pulse?[p.prior>p.gap?4:2,p.prior>p.gap?2:4]:pair?[3,1]:[p.prior,p.gap];
        return 'Focus repeats the change from '+duration(prior)+' to '+duration(gap)+' between taps.';
    }
    if(d.skill==='Jumps'){
        const direction=p.heading==null?'':', favoring movement '+['right','down-right','down','down-left','left','up-left','up','up-right'][Math.round(p.heading/45)%8];
        return 'Focus aims for '+d.spacing+' px jumps at '+duration(p.gap)+' intervals'+direction+'.';
    }
    return 'Focus repeats '+duration(p.gap)+' gaps with an accent on the third tap of each bar.';
}
function targets(plays,maps,skill){
    const pool=plays.filter(p=>maps[p.hash]&&p.passed&&!assisted(p)&&maps[p.hash].creator!=='Orbit');
    const recent=pool.slice(0,50);
    const comfortable=recent.filter(p=>p.accuracy>=90);
    const usable=comfortable.length>=4?comfortable:recent;
    const metric=(k,fb)=>{
        const center=rows=>median(rows.map(p=>maps[p.hash][k]).filter(n=>n>0));
        const current=center(usable),history=center(pool.filter(p=>p.accuracy>=90));
        return current==null?history??fb:history==null?current:.85*current+.15*history;
    };
    const evidence=plays.filter(p=>measured(p)&&p.analysis.bySkill[skill]?.notes>=3&&!assisted(p));
    const observations=evidence.map(p=>p.analysis.bySkill[skill]);
    const spacing=median(observations.map(x=>x.spacing).filter(x=>x>0));
    const fast=['Bursts','Streams'].includes(skill);
    const gap=median(observations.map(x=>x.gap).filter(x=>x>0 && x<=156));
    const pulse=skill==='Rhythm'&&evidence.length>0&&evidence.filter(p=>{
        const beat=60000/(maps[p.hash]?.bpm*p.rate),ratio=p.analysis.bySkill.Rhythm.gap/beat;
        return Math.abs(ratio-1)<.09 || Math.abs(ratio-.5)<.05;
    }).length>=evidence.length*.6;
    const tempo=median(evidence.map(p=>maps[p.hash]?.bpm*p.rate).filter(v=>v>0))||metric('bpm',140);
    const observed=practicePattern(evidence,maps,skill,tempo);
    const pattern=observed?.pattern??null;
    const base=fast&&gap?15000/gap:tempo;
    const score=skillProfile(evidence).find(s=>s.skill===skill);
    const recentRate=skillProfile(evidence.slice(0,30)).find(s=>s.skill===skill).rate;
    if(recentRate!=null)score.rate=recentRate*.75+score.rate*.25;
    let factor=score.rate==null?(fast?.8:.95):score.rate>=90?1:score.rate>=75?.94:.85;
    let od=metric('od',5),cs=metric('cs',4);
    // The suggestions are a starting point. Changing controls takes precedence
    // and the generator never reapplies these adjustments on top of a user edit.
    if(observed?.count>=3){
        if(observed.issue==='early'||observed.issue==='late')od-=clamp((observed.missBy||3)/6,.5,1);
        if(observed.issue==='offTarget')cs-=clamp((observed.aimBy||2)/4.48,.5,1);
        if(['noPress','sliderRelease','extraTargets'].includes(observed.issue))factor=Math.min(factor,.9);
    }
    const goal=clamp(Math.round((median((evidence.length?evidence:recent).filter(p=>p.passed)
        .slice(0,10).map(p=>p.accuracy).filter(Number.isFinite))??88)+2),75,99);
    const pairs=skill==='Rhythm'&&pattern?[pattern.gap,pattern.prior].every(n=>n===2||n===4):pulse;
    return {skill,pulse:pairs,bpm:clamp(Math.round(base*factor),70,240),ar:clamp(Math.round(metric('ar',7)*2)/2,1,10),
        od:clamp(Math.round(od*2)/2,1,10),cs:clamp(Math.round(cs*2)/2,2,7),
        bars:16,spacing:clamp(Math.round((observed?.spacing||spacing||185)*factor),pattern&&skill==='Jumps'?155:90,280),
        stars:clamp(metric('stars',2.5),.5,12),goal,pattern,reason:observed?.reason||'',cue:observed?.cue||'',
        evidence:evidence.length,base:Math.round(base),factor};
}
function recommend(plays,maps,skill,mastery,difficulty){
    const {stars:baseline,bpm}=targets(plays,maps,skill);
    const stars=Number.isFinite(difficulty)&&difficulty>0?difficulty:baseline;
    const played=new Set(plays.map(s=>s.hash));
    const candidates=Object.values(maps).map(m=>{
        const count=m.patterns[skill]||0, share=count/Math.max(1,m.objects);
        const fit=Math.min(1,Math.sqrt(share)*1.9)*Math.min(1,count/12);
        const distance=m.stars?Math.abs(m.stars-stars):.6;
        const pace=m.bpm?Math.abs(m.bpm-bpm)/Math.max(1,bpm):.5;
        let score=fit*1.2-distance*.9-pace*.28+(played.has(m.hash)?0:.22);
        if(m.stars>stars+.5)score-=1.2;
        if(mastery[m.hash]?.mastered)score-=2;
        return {m,count,played:played.has(m.hash),score};
    }).sort((a,b)=>b.score-a.score);
    const seen=new Set();
    const picks=candidates.filter(({m,count})=>{
        const name=(m.artist+'|'+m.title).toLowerCase();
        if(m.source==='Online' || m.creator==='Orbit' || seen.has(name)||mastery[m.hash]?.mastered||count<3||m.stars>stars+.65)return false;
        seen.add(name);return true;
    });
    // Repeat charts with evidence of missed or mistimed targets for this particular skill.
    const history=new Map();
    for(const play of plays){
        if(assisted(play)||play.custom)continue;
        const bucket=history.get(play.hash)||[];
        if(bucket.length<5)bucket.push(play);
        history.set(play.hash,bucket);
    }
    const repeats=[];
    for(const row of candidates){
        const {m,count}=row, recent=history.get(m.hash);
        if(!recent?.length||!m.objects||count<3||mastery[m.hash]?.mastered)continue;
        const evidence=recent.filter(p=>measured(p)&&p.analysis.bySkill[skill]?.notes>0);
        const totals=evidence.reduce((acc,p)=>{
            const sample=p.analysis.bySkill[skill];
            acc.notes+=sample.notes;acc.errors+=sample.notes-sample.clean;return acc;
        },{notes:0,errors:0});
        const weakness=totals.errors/(totals.notes+12);
        const last=evidence[0]||recent[0];
        repeats.push({...row,...totals,last,attempts:recent.length,priority:row.score+weakness*2.5+
            (evidence.length?.3:0)+Math.min(.25,(last.misses||0)/40)});
    }
    repeats.sort((a,b)=>b.priority-a.priority);
    return {stars,bpm,candidates,picks,repeats};
}

// Ratings and community tags refer to a whole set. Use the chart nearest the
// player's recent pace within each set, preserving the set's order from osu!.
function ratedForSkill(rows,stars,bpm,mastery,personalized){
    const choices=new Map();
    for(const m of rows){
        if(!m.searchTag||!m.id||m.mode!==0||m.ranked!==true)continue;
        if(personalized&&mastery[m.hash]?.mastered)continue;
        const distance=Math.abs(m.stars-stars);
        const speed=m.bpm?Math.abs(m.bpm-bpm)/Math.max(1,bpm):.5;
        const fit=distance+.25*speed+(m.stars>stars+.45?.25:0);
        const key=m.setId||m.id;
        if(!choices.has(key)||choices.get(key).fit>fit)choices.set(key,{m,fit});
    }
    const ranked=Array.from(choices.values());
    if(personalized)ranked.sort((a,b)=>a.fit-b.fit-(a.m.rating-b.m.rating)*.15);
    return ranked;
}

