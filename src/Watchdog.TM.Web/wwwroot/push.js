'use strict';
// V4.7.0: phone notifications through the ntfy app.
let pushState=null;
async function pushPage(){
 if($('pushForm'))return;
 const head=title('Phone notifications','Send temperature alarms to phones as push notifications.');
 $('content').innerHTML=head+'<div class="panel">Loading…</div>';
 const m=await api('push');if(!location.hash.startsWith('#push'))return;pushState=m;
 $('content').innerHTML=head+`<section class="panel"><h2>Setup</h2><ol class="push-steps"><li>Install the free <b>ntfy</b> app from Google Play or the App Store on each phone.</li><li>Tick <b>Send alarms to phones</b> below and select <b>Save and send test</b>.</li><li>In the app, select <b>+</b> and enter the channel name exactly as shown. Allow notifications when the phone asks.</li><li>Select <b>Save and send test</b> again. The phone should ring.</li></ol>
 <form id="pushForm"><label class="smtp-check"><input id="pushEnabled" type="checkbox" ${m.enabled?'checked':''}>Send alarms to phones</label>
 <div class="push-grid"><label>Channel name<input id="pushTopic" value="${esc(m.topic||m.suggestedTopic)}" minlength="16" maxlength="64" pattern="[A-Za-z0-9_\\-]{16,64}" title="16 to 64 letters, numbers, - or _" required autocomplete="off" spellcheck="false"></label><button type="button" id="pushGenerate" class="secondary">Generate new channel</button></div>
 <p class="muted"><b>Keep the channel name private.</b> Anyone who knows it can read these notifications. If it leaks or a staff member leaves, generate a new one and subscribe the phones again.</p>
 <details ${m.server!=='https://ntfy.sh'||m.hasToken?'open':''}><summary>Use your own ntfy server (optional)</summary><p class="muted">Choose the same server in the phone app when you subscribe.</p><div class="smtp-grid"><label>Server address<input id="pushServer" value="${esc(m.server)}" maxlength="255" required></label><label>Access token<input id="pushToken" type="password" autocomplete="new-password" maxlength="4096" placeholder="${m.hasToken?'Token saved - leave blank to keep':'Only if your server needs one'}"></label><label class="smtp-check"><input id="pushClearToken" type="checkbox">Clear saved access token</label></div></details>
 <div class="actions"><button type="submit">Save</button><button type="button" id="pushTest">Save and send test</button></div><p id="pushResult" role="status"></p></form></section>
 <section class="panel"><h2>Which sensors</h2><div id="pushReadiness"></div><div id="pushSensors"></div><p class="muted">Phones ring on a high alarm and a low alarm, and get a quieter message when the temperature returns to normal. Alarm limits and delay are set on the dashboard.</p></section>
 <section class="panel"><div class="trend-toolbar"><h2>Notification history</h2><button id="pushRefresh" class="secondary">Refresh</button></div><p class="muted">Sent means the notification server accepted it, not that a phone received it. If the internet is down, Watchdog keeps trying for 24 hours. This server needs an internet connection to reach phones, so keep email or an on-site alarm as a second warning.</p><p id="pushFault" class="error-text" role="status"></p><div id="pushHistory" class="scroll"></div></section>`;
 $('pushForm').onsubmit=e=>{e.preventDefault();savePush(false);};
 $('pushTest').onclick=()=>{if($('pushForm').reportValidity())savePush(true);};
 $('pushGenerate').onclick=async()=>{try{$('pushTopic').value=(await api('push')).suggestedTopic;$('pushResult').textContent='New channel name ready. Save it, then subscribe every phone to the new name.';}catch(e){error(e);}};
 $('pushRefresh').onclick=async()=>{try{const next=await api('push');if(next.revision!==pushState.revision)$('pushResult').textContent='Settings changed elsewhere. Reload the page before saving.';drawPush({...next,revision:pushState.revision});}catch(e){error(e);}};
 $('pushSensors').onchange=async e=>{const box=e.target.closest('[data-push-sensor]');if(!box)return;clear();$('pushSensors').querySelectorAll('input').forEach(x=>x.disabled=true);try{await api('push/sensor/'+box.dataset.pushSensor,{revision:pushState.revision,enabled:box.checked});}catch(err){error(err);}try{drawPush(await api('push'));}catch(err){error(err);}};
 drawPush(m);
}
async function savePush(test){const buttons=$('pushForm').querySelectorAll('button'),out=$('pushResult');buttons.forEach(b=>b.disabled=true);clear();out.className='';out.textContent=test?'Saving and sending test…':'Saving…';try{
 const saved=await api('push',{revision:pushState.revision,enabled:$('pushEnabled').checked,server:$('pushServer').value,topic:$('pushTopic').value,token:$('pushToken').value,clearToken:$('pushClearToken').checked});
 $('pushToken').value='';$('pushClearToken').checked=false;drawPush(await api('push'));$('pushToken').placeholder=pushState.hasToken?'Token saved - leave blank to keep':'Only if your server needs one';
 out.textContent=test?(await api('push/test',{})).message:saved.message;
 }catch(e){out.className='error-text';out.textContent=e.message;}finally{buttons.forEach(b=>b.disabled=false);}}
function drawPush(m){pushState=m;if(!$('pushSensors'))return;
 $('pushReadiness').innerHTML=m.readiness.length?`<p class="mail-readiness readiness-blocked"><strong>No alarms are sent to phones yet:</strong> ${m.readiness.map(esc).join(' ')}</p>`:'';
 $('pushSensors').innerHTML=m.sensors.map(x=>`<div class="push-sensor"><label class="smtp-check"><input type="checkbox" data-push-sensor="${x.id}" ${x.enabled?'checked':''}>${esc(x.name)}</label><span class="${x.issues.length?'error-text':'muted'}">${esc(x.issues.length?x.issues.join(' '):x.coverage)}</span></div>`).join('')||'<p>Add a sensor first.</p>';
 $('pushFault').textContent=m.fault;
 $('pushHistory').innerHTML=m.history.length?`<table><thead><tr><th>Observed</th><th>Sensor</th><th>Event</th><th>Status</th><th>Attempts</th><th>Details</th></tr></thead><tbody>${m.history.map(r=>`<tr><td>${esc(date(r.created))}</td><td>${esc(m.sensors.find(s=>s.id===r.sensor)?.name||'Removed sensor')}</td><td>${esc(r.kind)}</td><td>${esc(r.status)}</td><td>${r.attempts}</td><td>${esc(r.error)}</td></tr>`).join('')}</tbody></table>`:'<p class="muted">No notifications yet.</p>';}
