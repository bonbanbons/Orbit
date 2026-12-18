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
const practiceWeight=s=>(s.notes-s.clean+.4*s.lost)/(s.notes+60);
const modText=p=>(p.mods.length?p.mods.join(' '):'NM')+(p.rate!==1?' '+Number(p.rate.toFixed(2))+'×':'');
function skillProfile(plays){
    return skillNames.map(skill=>{
        const sum={skill,notes:0,clean:0,lost:0,offTarget:0,samples:0};
        for(const p of plays){
            if(!measured(p)||assisted(p))continue;
            const item=p.analysis.bySkill[skill];
            if(!item)continue;
            for(const k of ['notes','clean','lost','offTarget'])sum[k]+=item[k];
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
        const beat=60000/(maps[p.hash].bpm*p.rate),ratio=p.analysis.bySkill.Rhythm.gap/beat;
        return Math.abs(ratio-1)<.09 || Math.abs(ratio-.5)<.05;
    }).length>=evidence.length*.6;
    const tempo=median(evidence.map(p=>maps[p.hash]?.bpm*p.rate).filter(v=>v>0))||metric('bpm',140);
    const base=fast&&gap?15000/gap:tempo;
    const score=skillProfile(evidence).find(s=>s.skill===skill);
    const recentRate=skillProfile(evidence.slice(0,30)).find(s=>s.skill===skill).rate;
    if(recentRate!=null)score.rate=recentRate*.75+score.rate*.25;
    const factor=score.rate==null?(fast?.8:.95):score.rate>=90?1:score.rate>=75?.94:.85;
    return {skill,pulse,bpm:clamp(Math.round(base*factor),70,240),ar:clamp(Math.round(metric('ar',7)*2)/2,1,10),
        od:clamp(Math.round(metric('od',5)*2)/2,1,10),cs:clamp(Math.round(metric('cs',4)*2)/2,2,7),
        bars:16,spacing:clamp(Math.round((spacing||185)*factor),90,280),stars:clamp(metric('stars',2.5),.5,12),
        evidence:evidence.length,base:Math.round(base),factor};
}
function recommend(plays,maps,skill,mastery){
    const {stars,bpm}=targets(plays,maps,skill);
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

