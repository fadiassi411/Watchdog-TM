'use strict';
let trendData=null,trendRequest=0,trendBusy=false;
const localTime=d=>new Date(d.getTime()-d.getTimezoneOffset()*60000).toISOString().slice(0,16);
const intervalName=s=>s%3600===0?`${s/3600} h`:s%60===0?`${s/60} min`:`${s} sec`;
function history(){
 if($('historySensor'))return;
 const sensor=new URLSearchParams(location.hash.split('?')[1]||'').get('sensor');
 $('content').innerHTML=title('Temperature trends','Explore readings over time. Hover over the chart for details.')+`
 <section class="panel trend-controls"><div class="trend-filter-grid">
 <label>Sensor<select id="historySensor">${state.sensors.map(s=>`<option value="${s.id}" ${sensor===s.id?'selected':''}>${esc(s.name)}</option>`).join('')}</select></label>
 <label>Period<select id="period"><option value="1">Last hour</option><option value="6">Last 6 hours</option><option value="24" selected>Last 24 hours</option><option value="today">Today</option><option value="yesterday">Yesterday</option><option value="168">Last 7 days</option><option value="720">Last 30 days</option><option value="2160">Last 90 days</option><option value="8760">Last year</option><option value="custom">Custom period</option></select></label>
 <label>Chart interval<select id="trendInterval"><option value="0">Automatic</option>${[1,5,10,30,60,300,600,900,1800,3600,21600,86400].map(s=>`<option value="${s}">One point / ${intervalName(s)}</option>`).join('')}</select></label></div>
 <div class="trend-date-grid"><label>From<input id="from" type="datetime-local"></label><label>To<input id="to" type="datetime-local"></label><div class="actions"><button id="previousPeriod" class="secondary" aria-label="Previous period">←</button><button id="nextPeriod" class="secondary" aria-label="Next period">→</button><button data-action="history">Apply period</button></div></div>
 <div class="trend-toolbar"><div class="actions"><button id="zoomTrend" class="secondary">Zoom in</button><button id="resetTrend" class="secondary">Last 24 hours</button><label class="inline-check"><input id="followTrend" type="checkbox"> Follow latest (30 sec)</label></div><div class="actions export-actions"><button class="secondary" data-action="export">Export Excel</button><label class="inline-check">PDF report<select id="pdfReadings"><option value="true">Summary and all readings</option><option value="false">Summary only (1 page)</option></select></label><button class="secondary" data-action="export-pdf">Export PDF</button></div></div></section>
 <div id="trendMetrics" class="trend-metrics"></div>
 <section class="panel trend-panel"><div class="trend-heading"><div><span class="eyebrow">TEMPERATURE · °C</span><h2 id="trendTitle"></h2></div><span id="trendWindow" class="muted"></span></div><div class="trend-legend"><span><i class="legend-line"></i>Average</span><span><i class="legend-band"></i>Min–max range</span><span><i class="legend-gap"></i>No valid readings</span><span>Red / yellow dashed lines: current alarm limits</span></div><div id="trendChart" class="trend-chart" aria-live="polite"></div><p id="trendNote" class="muted"></p></section>
 <details class="panel recording-panel"><summary>Recording interval</summary><p>Choose how often Watchdog saves a reading for this sensor. This applies to future history.</p><div class="recording-controls"><label>Save one reading every<input id="recordCount" type="number" min="1" max="86400" step="1" value="1"></label><label>Unit<select id="recordUnit"><option value="1">Seconds</option><option value="60">Minutes</option><option value="3600">Hours</option></select></label><button id="saveRecording">Save interval</button></div><p id="recordNote" class="muted"></p><p id="recordResult" role="status"></p></details>`;
 $('period').onchange=()=>{setTrendPeriod();loadHistory().catch(error);};
 $('historySensor').onchange=()=>{recordingFields();loadHistory().catch(error);};
 $('trendInterval').onchange=()=>loadHistory().catch(error);
 for(const id of ['from','to'])$(id).onchange=()=>{$('period').value='custom';$('followTrend').checked=false;};
 $('previousPeriod').onclick=()=>shiftTrend(-1);$('nextPeriod').onclick=()=>shiftTrend(1);
 $('zoomTrend').onclick=()=>{const a=new Date($('from').value).getTime(),b=new Date($('to').value).getTime();if(b-a<240000)return;$('from').value=localTime(new Date(a+(b-a)/4));$('to').value=localTime(new Date(b-(b-a)/4));$('period').value='custom';$('followTrend').checked=false;loadHistory().catch(error);};
 $('resetTrend').onclick=()=>{$('period').value='24';setTrendPeriod();loadHistory().catch(error);};
 $('followTrend').onchange=()=>{if($('followTrend').checked){if(['custom','today','yesterday'].includes($('period').value))$('period').value='24';setTrendPeriod();loadHistory().catch(error);}};
 $('saveRecording').onclick=saveRecording;
 recordingFields();setTrendPeriod();loadHistory().catch(error);
}
function setTrendPeriod(){const p=$('period').value;if(p==='custom')return;let to=new Date(),from;if(p==='today'||p==='yesterday'){from=new Date();from.setHours(0,0,0,0);if(p==='yesterday'){to=new Date(from);from.setDate(from.getDate()-1);}}else from=new Date(to.getTime()-Number(p)*3600000);$('from').value=localTime(from);$('to').value=localTime(to);}
function shiftTrend(direction){const a=new Date($('from').value).getTime(),b=new Date($('to').value).getTime();if(!Number.isFinite(a+b)||b<=a)return;$('from').value=localTime(new Date(a+direction*(b-a)));$('to').value=localTime(new Date(b+direction*(b-a)));$('period').value='custom';$('followTrend').checked=false;loadHistory().catch(error);}
function range(){if(!$('historySensor')?.value)throw Error('Add a sensor first.');const a=new Date($('from').value),b=new Date($('to').value);if(!Number.isFinite(+a+ +b)||b<=a)throw Error('Choose an end time after the start time.');return `${$('historySensor').value}?from=${encodeURIComponent(a.toISOString())}&to=${encodeURIComponent(b.toISOString())}`;}
function recordingFields(){const s=state.sensors.find(s=>s.id===$('historySensor').value);if(!s)return;const n=s.sampleSeconds,unit=n%3600===0?3600:n%60===0?60:1;$('recordCount').value=n/unit;$('recordUnit').value=String(unit);const c=state.controllers.find(c=>c.id===s.controllerId);$('recordNote').textContent=`Currently one saved reading every ${intervalName(n)}. Controller reads every ${c?.pollSeconds??'—'} seconds; a faster recording interval does not create faster PLC readings.`;}
async function saveRecording(){const b=$('saveRecording');b.disabled=true;try{const seconds=Number($('recordCount').value)*Number($('recordUnit').value);if(!Number.isInteger(seconds)||seconds<1||seconds>86400)throw Error('Choose a recording interval between 1 second and 24 hours.');await api('recording/'+$('historySensor').value,{revision:state.revision,seconds});state=await api('state');recordingFields();$('recordResult').textContent='Saved. Live monitoring continues automatically.';}catch(e){error(e);}finally{b.disabled=false;}}
async function loadHistory(){
 const token=++trendRequest,chart=$('trendChart');if(!chart)return;
 trendBusy=true;chart.setAttribute('aria-busy','true');$('trendNote').textContent='Loading trend…';
 try{const query=range(),sensor=state.sensors.find(s=>s.id===$('historySensor').value);const data=await api('trend/'+query+'&seconds='+$('trendInterval').value);if(token!==trendRequest||chart!==$('trendChart'))return;
 trendData=data;drawTrend(data,sensor);
 }catch(e){if(token===trendRequest&&chart===$('trendChart')){chart.innerHTML='<div class="empty">Unable to load this trend. Adjust the period and try again.</div>';$('trendMetrics').innerHTML='';$('trendNote').textContent='';}throw e;}finally{if(token===trendRequest){trendBusy=false;chart.removeAttribute('aria-busy');}}
}
// Readings are joined while they arrive at their normal spacing. The chart interval can be much
// shorter than the recording interval (144 s against 10 min), which is not a gap.
function readingGap(times,expected,interval){
 const steps=times.slice(1).map((t,i)=>(t-times[i])/1000).sort((a,b)=>a-b),typical=steps.length?steps[Math.floor(steps.length/2)]:0;
 // PLC history arrives every 10 minutes whatever the live recording interval is; never assume slower than that.
 return (Math.max(expected,Math.min(600,typical))*1.5+interval)*1000;
}
function lineSegments(points,time,valid,interrupted,gap){
 const segments=[];let segment=[];const end=()=>{if(segment.length)segments.push(segment);segment=[];};
 for(const p of points){if(!valid(p)){end();continue;}const last=segment.at(-1);if(last&&(time(p)-time(last)>gap||interrupted(p)))end();segment.push(p);if(interrupted(p))end();}
 end();return segments;
}
// A faint dashed line keeps the trend continuous but shows that nothing was measured in between.
function lineBridges(segments,x,y,color){return segments.slice(1).map((next,i)=>{const a=segments[i].at(-1),b=next[0];return `<line class="trend-bridge" x1="${x(a)}" y1="${y(a)}" x2="${x(b)}" y2="${y(b)}" stroke="${color}" stroke-width="1.5" stroke-dasharray="3 5" stroke-opacity=".55"/>`;}).join('');}
function drawTrend(data,sensor){
 const points=data.points.map(p=>({...p,time:+new Date(p.at)})),valid=points.filter(p=>p.average!=null),count=valid.reduce((n,p)=>n+p.valid,0),mean=count?valid.reduce((n,p)=>n+p.average*p.valid,0)/count:null;
 const format=n=>n==null?'—':n.toFixed(sensor?.decimals??1)+' °C';
 const lo=valid.length?Math.min(...valid.map(p=>p.minimum)):null,hi=valid.length?Math.max(...valid.map(p=>p.maximum)):null;
 $('trendMetrics').innerHTML=[['Minimum',lo],['Average',mean],['Maximum',hi]].map(([label,n])=>`<div><span>${label}</span><strong>${format(n)}</strong></div>`).join('');
 $('trendTitle').textContent=sensor?.name||'Temperature';$('trendWindow').textContent=new Date(data.from).toLocaleString()+' — '+new Date(data.to).toLocaleString();
 const requested=Number($('trendInterval').value);$('trendNote').textContent=`${points.some(p=>p.simulated>0)?'Includes demonstration readings. ':''}One chart point per ${intervalName(data.intervalSeconds)} · Each point shows the average and min–max of available readings. ${requested&&requested<data.intervalSeconds?'Interval enlarged to keep this period readable. ':''}Faint dashed sections have no valid readings. Excel and PDF export original readings (up to 31 days) and mark high temperatures red and low temperatures yellow, using the present limits.`;
 if(!valid.length){$('trendChart').innerHTML='<div class="empty">No valid readings in this period. Choose a different period or check the sensor connection.</div>';return;}
 const from=+new Date(data.from),to=+new Date(data.to),w=1100,h=370,left=65,right=25,top=28,bottom=48;
 let min=Math.min(lo,sensor?.softwareLowLimit??lo,sensor?.softwareHighLimit??lo),max=Math.max(hi,sensor?.softwareHighLimit??hi,sensor?.softwareLowLimit??hi),pad=Math.max((max-min)*.12,.5);min-=pad;max+=pad;
 const x=t=>left+(t-from)/(to-from)*(w-left-right),y=v=>top+(max-v)/(max-min)*(h-top-bottom);
 let grid='';for(let i=0;i<=5;i++){const v=min+(max-min)*i/5,yy=y(v);grid+=`<line x1="${left}" y1="${yy}" x2="${w-right}" y2="${yy}" stroke="#e5edf1"/><text x="${left-12}" y="${yy+4}" text-anchor="end">${v.toFixed(1)}</text>`;}
 for(let i=0;i<=4;i++){const t=from+(to-from)*i/4;grid+=`<text x="${x(t)}" y="${h-18}" text-anchor="${i===0?'start':i===4?'end':'middle'}">${esc(new Date(t).toLocaleString([],to-from>172800000?{month:'short',day:'numeric',hour:'2-digit',minute:'2-digit'}:{hour:'2-digit',minute:'2-digit',month:'short',day:'numeric'}))}</text>`;}
 const segments=lineSegments(points,p=>p.time,p=>p.average!=null,p=>p.missing>0,readingGap(valid.map(p=>p.time),Math.max(data.intervalSeconds,sensor?.sampleSeconds||0),data.intervalSeconds)),bridges=lineBridges(segments,p=>x(p.time),p=>y(p.average),'#078c86');
 const paths=segments.map(seg=>{const line=seg.map((p,i)=>`${i?'L':'M'}${x(p.time)},${y(p.average)}`).join(' '),band=seg.map((p,i)=>`${i?'L':'M'}${x(p.time)},${y(p.maximum)}`).join(' ')+' '+[...seg].reverse().map(p=>`L${x(p.time)},${y(p.minimum)}`).join(' ')+' Z';return `<path d="${band}" fill="#08968a22"/><path d="${line}" fill="none" stroke="#078c86" stroke-width="2.5" stroke-linejoin="round" stroke-linecap="round"/>${seg.length===1?`<circle cx="${x(seg[0].time)}" cy="${y(seg[0].average)}" r="3" fill="#078c86"/>`:''}`;}).join('');
 let limits='';for(const [value,color,label] of [[sensor?.softwareHighLimit,'#c52b32','High'],[sensor?.softwareLowLimit,'#b98b00','Low']])if(value!=null)limits+=`<line x1="${left}" x2="${w-right}" y1="${y(value)}" y2="${y(value)}" stroke="${color}" stroke-dasharray="7 5"/><text x="${w-right}" y="${y(value)-6}" text-anchor="end" fill="${color}">${label} ${esc(value)} °C</text>`;
 $('trendChart').innerHTML=`<svg id="trendSvg" viewBox="0 0 ${w} ${h}" role="img" aria-label="${esc(sensor?.name)} temperature trend; minimum ${format(lo)}, average ${format(mean)}, maximum ${format(hi)}" tabindex="0">${grid}${limits}${bridges}${paths}<line id="trendCursor" y1="${top}" y2="${h-bottom}" stroke="#657985" stroke-dasharray="3 3" visibility="hidden"/></svg><div id="trendTooltip" class="trend-tooltip" hidden></div>`;
 const svg=$('trendSvg'),tooltip=$('trendTooltip');let index=0;
 function show(p){const xx=x(p.time);$('trendCursor').setAttribute('x1',xx);$('trendCursor').setAttribute('x2',xx);$('trendCursor').setAttribute('visibility','visible');tooltip.hidden=false;tooltip.style.left=Math.max(0,Math.min(xx/w*svg.clientWidth,svg.clientWidth-235))+'px';tooltip.innerHTML=`<strong>${esc(date(p.at))}</strong><span>Average ${format(p.average)}</span><span>Min ${format(p.minimum)} · Max ${format(p.maximum)}</span><small>${p.missing?'Interrupted interval · ':''}${p.valid} valid readings</small>`;}
 svg.onpointermove=e=>{const t=from+((e.clientX-svg.getBoundingClientRect().left)/svg.clientWidth*w-left)/(w-left-right)*(to-from);index=points.reduce((best,p,i)=>Math.abs(p.time-t)<Math.abs(points[best].time-t)?i:best,0);show(points[index]);};svg.onpointerleave=()=>{tooltip.hidden=true;$('trendCursor').setAttribute('visibility','hidden');};svg.onkeydown=e=>{if(['ArrowLeft','ArrowRight'].includes(e.key)){e.preventDefault();index=Math.max(0,Math.min(points.length-1,index+(e.key==='ArrowRight'?1:-1)));show(points[index]);}};
}
// Fetched rather than opened as a link, so a refused report shows its reason on this page.
async function exportPdf(){
 const query=range(),sensor=state.sensors.find(s=>s.id===$('historySensor').value),day=$('from').value.slice(0,10);
 if(new Date($('to').value)-new Date($('from').value)>31*86400000)throw Error('PDF export supports up to 31 days. Choose a shorter export period.');
 const button=document.querySelector('[data-action=export-pdf]');button.textContent='Creating PDF…';
 try{
  const r=await fetch('/api/export/'+query.replace('?','/pdf?')+'&readings='+$('pdfReadings').value);
  if(!r.ok)throw Error((await r.json().catch(()=>({}))).error||(r.status===401?'Sign in again, then repeat the export.':'The PDF report could not be created.'));
  const url=URL.createObjectURL(await r.blob()),link=document.createElement('a');link.href=url;link.download=`Watchdog-report-${(sensor?.name||'sensor').replace(/[\\/:*?"<>|\s]+/g,'-')}-${day}.pdf`;
  document.body.append(link);link.click();link.remove();setTimeout(()=>URL.revokeObjectURL(url),60000);
 }finally{button.textContent='Export PDF';}
}
setInterval(()=>{if($('followTrend')?.checked&&!trendBusy&&!document.hidden){setTrendPeriod();loadHistory().catch(error);}},30000);
