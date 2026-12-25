'use strict';
// V4.8.0: send alarm limits to a PLC. The server checks every rule; this page only collects the registers.
let limitState=null;
const limitLabels={Confirmed:'PLC confirmed',Sending:'Sending…',NotSent:'Not sent to PLC',NotReady:'Not sent to PLC'};
function limitStatus(x){return x?`<b class="${x.state==='Confirmed'?'limit-ok':x.state==='Sending'?'muted':'error-text'}">${esc(limitLabels[x.state]||x.state)}</b> ${esc(x.message)}${x.confirmedAt?` <small>${x.state==='Confirmed'?'Checked':'Last confirmed'} ${esc(date(x.confirmedAt))}</small>`:''}`:'';}
// One line under the limits on a dashboard block; empty for sensors whose limits stay inside Watchdog.
function plcLimitLine(sensor,entry){return !sensor.sentToPlc?'':`<p class="plc-limit-line">${limitStatus(entry?.plcLimits)||'<span class="muted">Limits are sent to the PLC during live monitoring only.</span>'}</p>`;}
const limitText=v=>v==null?'Off':esc(v)+' °C';
async function plcLimitsPage(){
 if($('limitControllers'))return;
 const head=title('Alarm limits to PLC','Send the High and Low limits to a PLC, so it can start its dialler or buzzer even when this computer is off.');
 $('content').innerHTML=head+'<div class="panel">Loading…</div>';
 const m=await api('plc-limits');if(!location.hash.startsWith('#plc-limits'))return;limitState=m;
 $('content').innerHTML=head+`<section class="panel"><h2>Before you turn this on</h2><ol class="push-steps"><li>Add the limit registers to the PLC program. The <a href="help/PLC-alarm-limits.txt" target="_blank" rel="noopener">PLC program guide</a> shows every network.</li><li>Enter the first register for each sensor, for example <b>420</b> for D420. Each sensor uses 5 registers.</li><li>Select <b>Check PLC registers</b>. This only reads.</li><li>Tick <b>Send alarm limits to this PLC</b> and save.</li></ol>
 <p class="muted">Watchdog writes only when the PLC has different values, and only if it finds the setup mark ${m.mark} in the fifth register. Change limits only in Watchdog: values changed on an operator panel are replaced. Alarm delay and hysteresis are not sent; the PLC uses its own timer.</p></section>
 <div id="limitControllers">${m.controllers.map((c,i)=>`<form class="panel" data-limit-controller="${c.id}"><h2>${esc(c.name)}</h2>${c.active?'':'<p class="error-text">This controller is disabled, so nothing is sent.</p>'}
 <label class="smtp-check"><input type="checkbox" name="enabled" ${c.enabled?'checked':''}>Send alarm limits to this PLC</label>
 <div class="scroll"><table><thead><tr><th>Sensor</th><th>First register</th><th>High</th><th>Low</th><th>Low alarm</th><th>Status</th></tr></thead><tbody>${c.sensors.map((s,n)=>`<tr data-limit-sensor="${s.id}"><td>${esc(s.name)}</td><td><label class="limit-register">D<input type="number" min="${m.firstRegister}" max="${m.lastRegister}" step="1" value="${s.register??''}" placeholder="${420+n*5}" aria-label="First register for ${esc(s.name)}"></label></td><td data-limit-high></td><td data-limit-low></td><td><label class="smtp-check"><input type="checkbox" ${s.lowAlarm?'checked':''}>Also start the PLC alarm</label></td><td data-limit-status></td></tr>`).join('')}</tbody></table></div>
 <div class="actions"><button>Save</button><button type="button" class="secondary" data-limit-test>Check PLC registers</button></div><div data-limit-result role="status"></div></form>`).join('')||'<div class="panel empty">Add a Modbus TCP or RTU controller first.</div>'}</div>`;
 for(const form of $('limitControllers').querySelectorAll('form')){form.onsubmit=e=>{e.preventDefault();saveLimits(form);};form.querySelector('[data-limit-test]').onclick=()=>{if(form.reportValidity())testLimits(form);};}
 drawLimits(m);
}
// Refreshes limits and status only, so registers being typed are not lost.
function drawLimits(m){for(const c of m.controllers)for(const s of c.sensors){const row=document.querySelector(`[data-limit-sensor="${s.id}"]`);if(!row)continue;row.querySelector('[data-limit-high]').innerHTML=limitText(s.high);row.querySelector('[data-limit-low]').innerHTML=limitText(s.low);row.querySelector('[data-limit-status]').innerHTML=!c.enabled||s.register==null?'<span class="muted">Not used</span>':limitStatus(s.status)||`<span class="muted">${m.simulation?'Waiting for live monitoring':'Waiting'}</span>`;}}
function limitInput(form){return{revision:limitState.revision,enabled:form.elements.enabled.checked,sensors:[...form.querySelectorAll('[data-limit-sensor]')].map(r=>({id:r.dataset.limitSensor,register:r.querySelector('input[type=number]').value===''?null:Number(r.querySelector('input[type=number]').value),lowAlarm:r.querySelector('input[type=checkbox]').checked}))};}
async function limitAction(form,working,action){const out=form.querySelector('[data-limit-result]'),buttons=$('limitControllers').querySelectorAll('button');clear();buttons.forEach(b=>b.disabled=true);out.className='';out.textContent=working;try{out.innerHTML=await action();}catch(e){out.className='error-text';out.textContent=e.message;}finally{buttons.forEach(b=>b.disabled=false);}}
function saveLimits(form){
 const c=limitState.controllers.find(x=>x.id===form.dataset.limitController),input=limitInput(form);
 if(input.enabled&&!c.enabled&&!confirm(`Let Watchdog write alarm limits to ${c.name}?\n\nThe PLC will use the limits set in Watchdog. A limit that is Off in Watchdog is also off in the PLC, so its dialler or buzzer will not start for it.`))return;
 limitAction(form,'Saving…',async()=>{const saved=await api('plc-limits/'+c.id,input);limitState=await api('plc-limits');drawLimits(limitState);return esc(saved.message);});
}
function testLimits(form){limitAction(form,'Reading the PLC…',async()=>{const r=await api(`plc-limits/${form.dataset.limitController}/test`,limitInput(form));return `<div class="scroll"><table><thead><tr><th>Sensor</th><th>Registers</th><th>Values now: high, low, high on, low on, mark</th><th>Result</th></tr></thead><tbody>${r.rows.map(x=>`<tr><td>${esc(x.name)}</td><td>D${x.register} to D${x.register+4}</td><td>${x.values.map(esc).join(', ')}</td><td class="${x.ready?'limit-ok':'error-text'}">${x.ready?'Ready':esc(x.problem)}</td></tr>`).join('')}</tbody></table></div>`;});}
setInterval(async()=>{if(document.hidden||$('workspace').hidden||location.hash!=='#plc-limits'||!$('limitControllers'))return;try{const m=await api('plc-limits');if(m.revision===limitState.revision)drawLimits(m);}catch{}},5000);
