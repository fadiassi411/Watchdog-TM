'use strict';
// The dashboard answers one question first: which fridge is wrong? Each block then shows its last 24 hours
// drawn through its own allowed range. Only changed blocks are redrawn, so focus and scrolling stay in place.
const DAY=86400000,TRACE_EVERY=300000;
let traces=new Map(),tracesAt=0,tracesBusy=false,drawn=new Map(),lastReceived=null,lost=false;
const problems={OFFLINE:'Controller is offline',STALE:'Reading is too old','SENSOR FAULT':'Sensor fault',DISABLED:'Disabled',RETIRED:'Retired'};
const shortTime=(v,seconds='2-digit')=>{if(!v||v.startsWith('0001'))return 'never';const d=new Date(v);return d.toDateString()===new Date().toDateString()?d.toLocaleTimeString([],{hour:'2-digit',minute:'2-digit',second:seconds??undefined}):d.toLocaleString();};
const degrees=(s,v)=>esc(v.toFixed(s.decimals))+' °C';
const shownLimit=v=>esc(Number(Number(v).toFixed(3)));

function condition(s){
 const entry=state.readings.find(x=>x.id===s.id),r=entry?.reading,ok=r?.quality==='VALID',level=ok&&entry.alarm==='High'?'high':ok&&entry.alarm==='Low'?'low':'';
 const limits=s.softwareHighLimit!=null||s.softwareLowLimit!=null;
 const off=r?.quality==='DISABLED';
 return {s,entry,r,ok,off,level,status:entry?.alarmStatus,limits,
  text:level==='high'?'High temperature':level==='low'?'Low temperature':!ok?(problems[r?.quality]||r?.quality||'Waiting for a reading'):limits?'In range':'No alarm limits'};
}
const activeSensors=()=>state.sensors.filter(s=>!s.retired);

function dashboard(){
 const sensors=activeSensors(),root=$('content'),key=sensors.map(s=>s.id).join();let board=root.querySelector('.board');
 if(!board||board.dataset.key!==key||board.querySelector('.arranging')){
  drawn=new Map();
  root.innerHTML=`<div class="board"><div class="board-head"><div id="boardAnswer" aria-live="polite"></div>${can('arrange-dashboard')&&sensors.length>1?'<button class="secondary" data-arrange-start>Arrange blocks</button>':''}</div><div id="boardAttention"></div><div class="grid">${sensors.map(s=>`<article data-sensor="${s.id}"></article>`).join('')}</div>${sensors.length?'':`<div class="panel empty"><h2>No sensors yet</h2><p>${pageAllowed('controllers')?'Add a controller, then add its temperature sensors.':'Ask the Administrator to add sensors or give your user level access to them.'}</p>${pageAllowed('controllers')?'<a class="button" href="#controllers">Add a controller</a>':''}</div>`}</div>`;
  board=root.querySelector('.board');board.dataset.key=key;
 }
 lastReceived=new Date();
 const all=sensors.map(condition);
 redraw('answer',$('boardAnswer'),answer(all));
 redraw('attention',$('boardAttention'),attention(all));
 for(const c of all)drawCard(c);
 loadTraces();
}

// Replace only what changed, and give the keyboard its place back.
function redraw(key,element,html){
 if(!element||drawn.get(key)===html)return;
 const focusable='a,button',index=element.contains(document.activeElement)?[...element.querySelectorAll(focusable)].indexOf(document.activeElement):-1;
 element.innerHTML=html;drawn.set(key,html);
 if(index>=0)element.querySelectorAll(focusable)[index]?.focus({preventScroll:true});
}

function answer(all){
 const alarms=all.filter(c=>c.level),faults=all.filter(c=>!c.ok&&!c.off),off=all.filter(c=>c.off).length,open=all.filter(c=>c.ok&&!c.limits),good=all.filter(c=>c.ok&&!c.level&&c.limits).length,n=all.length-off;
 const sensors=k=>k===1?'1 sensor':k+' sensors';
 let text,tone='good';
 if(!n)text=off?'All sensors are disabled':'No temperatures to show',tone='fault';
 else if(alarms.length===1){text=`${esc(alarms[0].s.name)} is too ${alarms[0].level==='high'?'warm':'cold'}`;tone=alarms[0].level;}
 else if(alarms.length){text=`${alarms.length} temperatures are out of range`;tone=alarms.some(c=>c.level==='high')?'high':'low';}
 else if(faults.length){text=faults.length===n?'No valid readings':`${sensors(faults.length)} ${faults.length===1?'has':'have'} no valid reading`;tone='fault';}
 else if(good===n)text=n===1?'The temperature is in range':`All ${n} temperatures are in range`;
 else {text=good?`${good} of ${n} temperatures are in range`:`${sensors(n)} reading`;tone='fault';}
 const notes=[];
 if(alarms.length&&good)notes.push(`${good} of ${n} are in range.`);
 if(alarms.length&&faults.length)notes.push(`${sensors(faults.length)} ${faults.length===1?'has':'have'} no valid reading.`);
 if(open.length)notes.push(`${sensors(open.length)} ${open.length===1?'has':'have'} no alarm limits, so Watchdog cannot warn you about ${open.length===1?'it':'them'}.`);
 if(off)notes.push(`${sensors(off)} ${off===1?'is':'are'} disabled.`);
 return `<h1 class="answer ${tone}">${text}</h1>${state.site||notes.length?`<p class="lead">${[state.site?esc(state.site)+(/[.!?]$/.test(state.site)?'':'.'):'',...notes].filter(Boolean).join(' ')}</p>`:''}`;
}

function acknowledge(c){return c.status?.acknowledgedAt?`<span class="acknowledged">Acknowledged ${esc(shortTime(c.status.acknowledgedAt,null))}</span>`:`<button data-acknowledge="${c.s.id}" data-episode="${esc(c.status?.episode)}">Acknowledge alarm</button>`;}
function attention(all){
 const alarms=all.filter(c=>c.level),faults=all.filter(c=>!c.ok&&!c.off);if(!alarms.length&&!faults.length)return '';
 const rows=alarms.map(c=>{const limit=c.level==='high'?c.s.softwareHighLimit:c.s.softwareLowLimit;
  return `<li class="${c.level}"><strong class="figure">${degrees(c.s,c.r.temperature)}</strong><div><b>${esc(c.s.name)}</b><span>${limit==null?'':`${c.level==='high'?'High':'Low'} limit ${shownLimit(limit)} °C. `}${c.status?.since?'Since '+esc(shortTime(c.status.since,null))+'.':''}</span></div>${acknowledge(c)}</li>`;});
 if(faults.length)rows.push(`<li class="fault"><strong class="figure">—</strong><div><b>${faults.slice(0,6).map(c=>esc(c.s.name)).join(', ')}${faults.length>6?` and ${faults.length-6} more`:''}</b><span>No valid reading, so temperature alarms cannot work here. Check the controller and the sensor.</span></div></li>`);
 return `<ul class="attention" aria-label="Needs attention">${rows.join('')}</ul>`;
}

function drawCard(c){
 const element=$('content').querySelector(`article[data-sensor="${c.s.id}"]`);if(!element)return;
 const name=`temperature-card ${c.level?'alarm-'+c.level:c.ok?(c.limits?'':'no-limits'):'no-reading'} ${c.status?.acknowledgedAt?'alarm-acknowledged':''}`.replace(/\s+/g,' ').trim();
 if(element.className!==name)element.className=name;
 redraw(c.s.id,element,card(c));
}
function card(c){
 const {s,r,ok,status,entry}=c,controller=state.controllers.find(x=>x.id===s.controllerId),limit=(kind,value)=>`<button class="limit-${kind}" data-alarm="${s.id}" data-focus="${kind}" aria-label="${kind==='high'?'High':'Low'} alarm limit for ${esc(s.name)}: ${value==null?'off':shownLimit(value)+' °C'}. Change"><span>${kind==='high'?'High':'Low'}</span><strong>${value==null?'Off':shownLimit(value)+'°'}</strong></button>`;
 return `<div class="card-head"><div><h2>${esc(s.name)}</h2><p>${esc([s.location,controller?.name].filter(Boolean).join(', '))}</p></div><span class="condition">${esc(c.text)}</span></div>
 <div class="reading">${r?.temperature==null?'—':esc(r.temperature.toFixed(s.decimals))}<small>°C</small></div>
 ${!ok&&r?.temperature!=null?'<p class="card-note">This is the last known reading. Temperature alarms are not available.</p>':''}
 <div class="range-window"><div class="trace">${trace(c)}</div><div class="alarm-limits">${limit('high',s.softwareHighLimit)}${limit('low',s.softwareLowLimit)}</div></div>
 ${ok&&status?.pending?`<p class="card-note">${esc(status.pending)} alarm starts if this continues for ${s.alarmDelaySeconds} seconds.</p>`:''}
 ${plcLimitLine(s,entry)}
 <div class="card-foot"><span>Read ${esc(shortTime(r?.at))}</span><span>Register ${s.temperatureOffset??'not set'}</span><a href="#history?sensor=${s.id}">Open trend</a></div>`;
}

// The shaded zone is the allowed range. The line is teal inside it, red above High and yellow below Low.
function trace(c){
 const {s,r,ok}=c,W=300,H=100,now=Date.now(),from=now-DAY,high=s.softwareHighLimit,low=s.softwareLowLimit;
 const points=(traces.get(s.id)?.points||[]).filter(p=>p.time>=from);
 const values=points.filter(p=>p.average!=null).flatMap(p=>[p.minimum,p.maximum]);if(r?.temperature!=null)values.push(r.temperature);
 if(!values.length)return '<div class="trace-empty">No readings in the last 24 hours</div>';
 const seen=[Math.min(...values),Math.max(...values)];
 for(const v of [high,low])if(v!=null)values.push(v);
 let min=Math.min(...values),max=Math.max(...values);const pad=Math.max((max-min)*.16,.4);min-=pad;max+=pad;
 const x=t=>((t-from)/DAY*(W-8)).toFixed(1),y=v=>Number(((max-v)/(max-min)*H).toFixed(1)),top=high==null?0:y(high),bottom=low==null?H:y(low);
 const line=points.slice();if(ok&&r?.temperature!=null)line.push({time:now,average:r.temperature,missing:0});
 const times=line.filter(p=>p.average!=null).map(p=>p.time),gap=readingGap(times,Math.max(900,s.sampleSeconds||0),900);
 const path=lineSegments(line,p=>p.time,p=>p.average!=null,()=>false,gap).map(seg=>seg.map((p,i)=>`${i?'L':'M'}${x(p.time)},${y(p.average)}`).join(' ')+(seg.length===1?'h.1':'')).join(' ');
 const id='trace-'+s.id,zone=(name,a,b)=>b>a?`<clipPath id="${id}-${name}"><rect x="0" y="${a}" width="${W}" height="${(b-a).toFixed(1)}"/></clipPath><path class="line ${name}" d="${path}" clip-path="url(#${id}-${name})"/>`:'';
 const edge=(v,name)=>v==null?'':`<path class="edge ${name}" d="M0,${y(v)}H${W}"/>`;
 const spoken=points.length?`Last 24 hours: from ${seen[0].toFixed(s.decimals)} to ${seen[1].toFixed(s.decimals)} °C`:'Present temperature against the allowed range';
 return `<svg viewBox="0 0 ${W} ${H}" preserveAspectRatio="none" role="img" aria-label="${esc(spoken)}">${high==null&&low==null?'':`<rect class="allowed" x="0" y="${top}" width="${W}" height="${Math.max(0,bottom-top).toFixed(1)}"/>`}${edge(high,'high')}${edge(low,'low')}${zone('high',0,top)}${zone('inside',top,bottom)}${zone('low',bottom,H)}${!ok||r?.temperature==null?'':`<path class="now" d="M${x(now)},${y(r.temperature)}h.01"/>`}</svg><div class="trace-times"><span>${points.length?'24 hours ago':''}</span><span>Now</span></div>`;
}

async function loadTraces(){
 if(tracesBusy||!can('trends')||Date.now()-tracesAt<TRACE_EVERY&&activeSensors().every(s=>traces.has(s.id)||Date.now()-tracesAt<60000))return;
 tracesBusy=true;tracesAt=Date.now();
 try{
  const to=new Date(),from=new Date(to-DAY),query=`?from=${encodeURIComponent(from.toISOString())}&to=${encodeURIComponent(to.toISOString())}&seconds=900`;
  for(const s of activeSensors()){
   if(!$('content').querySelector('.board')||document.hidden){tracesAt=0;break;}
   const data=await api('trend/'+s.id+query);traces.set(s.id,{points:data.points.map(p=>({...p,time:+new Date(p.at)}))});
   const current=state.sensors.find(x=>x.id===s.id);if(current&&!arranging&&$('content').querySelector('.board'))drawCard(condition(current));
  }
 }catch{/* The live readings matter more than the background line; it is tried again within a minute. */tracesAt=Date.now()-TRACE_EVERY+60000;}
 finally{tracesBusy=false;}
}

// Old numbers must never look live.
function connectionLost(now){
 if(now===lost)return;lost=now;document.body.classList.toggle('connection-lost',now);
 if(now){$('status').className='status fault';$('status').textContent='Connection to the Watchdog server is lost.'+(lastReceived?` These are the last readings, received at ${lastReceived.toLocaleTimeString()}.`:'')+' Trying again every 5 seconds.';}
 else{clear();if(state)showStatus();}
}
