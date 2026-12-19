const featureStyle=document.createElement('style');
featureStyle.textContent=`
.extra{padding:12px 0;border-bottom:1px solid var(--line);overflow-wrap:anywhere}
.extra summary{cursor:pointer;font-weight:600;padding:6px 0}
.extra textarea,.extra input:not([type=checkbox]){width:100%}
.extra label{display:flex;align-items:center;gap:9px;margin:12px 0}
.extra .line input{flex:1;min-width:120px}
#blockLog{max-height:190px;overflow:auto;color:#c2cbc6;font-size:13px;line-height:1.65}
#url.insecure{color:#ffbb73}
`;
document.head.append(featureStyle);
const sections=(title,content,open=false)=>'<details class="extra" '+(open?'open':'')+'><summary>'+esc(title)+'</summary>'+content+'</details>';
const checkField=(id,text,checked)=>'<label><input id="'+id+'" type="checkbox" '+(checked?'checked':'')+'>'+esc(text)+'</label>';
function privacyBody(m){
 const p=m.policy;
 return (m.site&&!state.privateMode?sections('Site controls · '+m.site,
 checkField('siteJS','Allow JavaScript',p.scripts)+checkField('sitePlay','Allow autoplay',p.autoplay)+checkField('siteForget','Clear cookies when the last site tab closes',p.forget)+
 '<label'+hintAttr('siteZoom')+'>Zoom (%)<input id="siteZoom" type="number" min="50" max="250" placeholder="Browser default" value="'+(p.zoom||'')+'"></label>'+button('siteSave','Apply and reload','data-site="'+esc(m.site)+'"')):'')+
 sections('Blocked requests','<p id="siteCount"></p><div id="blockLog"></div>',true)+
 (state.privateMode?'':sections('Blocklist subscriptions','<p>One HTTPS URL per line. Domain and hosts rules only. Lists refresh daily while browsing.</p><div class="line">'+button('easy','+ EasyList')+button('easyPrivacy','+ EasyPrivacy')+'</div><textarea rows="4" id="feeds"'+hintAttr('feeds')+'>'+esc(m.lists.join('\n'))+'</textarea><p>'+esc(m.updated)+' · '+m.rules+' domains</p>'+button('lists','Save and refresh')))+
 sections('Proxy and Tor',(state.privateMode?'':'<label class="setting extSwitch"><span class="grow"><b>Tor</b><small>On lets the toolbar onion open a Tor window through localhost 9050. Off closes any Tor window.</small></span><input type="checkbox" role="switch" id="torSwitch" aria-label="Tor" '+(opt.tor!==false?'checked':'')+'></label>')+'<p>Open a private window using an HTTP or SOCKS5 proxy. Tor requires a running local SOCKS service. Routing applies to web traffic in that window. Non-proxied WebRTC UDP is disabled.</p><input id="proxy" aria-label="Proxy endpoint"'+hintAttr('proxy')+' value="'+esc(m.route||'socks5://127.0.0.1:9050')+'"><div class="line">'+button('proxyWindow','Open proxy window')+button('torWindow','Tor · localhost 9050')+'</div>');
}
let insecureRequest,pendingFill;
function featureAction(a,el,val){
 if(wave2Action(a,el)||wave4Action(a,el))return true;
 switch(a){
 case 'speak':case 'silence':
  $('narrate').disabled=a==='speak';send('speech',{op:a==='speak'?'read':'stop',rate:Number(val('readRate'))});break;
 case 'palette':show(a);send('palette');break;
 case 'pickResult':chooseResult(Number(el.dataset.index));break;
 case 'workspace':send('workspace',{op:el.dataset.op,value:el.dataset.name||val('workspaceName')});break;
 case 'collapse':{
  const key=el.dataset.group;
  if(collapsed.has(key))collapsed.delete(key);else collapsed.add(key);
  sync();break
 }
 case 'container':send('container',{value:el.dataset.value});break;
 case 'profileSync':send('profileSync',{op:el.dataset.op});break;
 case 'saveSubmitted':send(a);$('loginOffer').hidden=true;break;
 case 'fillOffer':$('loginOffer').hidden=true;if(state.site===offer.dataset.site){send('vault',{op:'fillSite'})}break;
 case 'hideOffer':$('loginOffer').hidden=true;break;
 case 'defaultBrowser':if(state.privateMode){notice('Unavailable in a private tab.');break}send('defaultBrowser');break;
 case 'archive':{
  const target=el?.dataset.url||tab.url||'';
  paywallBar.hidden=true;
  if(!/^https:\/\//i.test(target)){notice('Open an HTTPS page first.');break}
  send('archive',{op:'open',value:target});break
 }
 case 'hidePaywall':paywallBar.hidden=true;paywallSeen.add(paywallBar.dataset.url);send('archive',{op:'dismiss',value:paywallBar.dataset.url});break;
 case 'siteSave':
  if(!$('siteZoom').reportValidity())return true;
  send('protection',{op:'site',value:el.dataset.site,scripts:$('siteJS').checked,autoplay:$('sitePlay').checked,forget:$('siteForget').checked,zoom:Number(val('siteZoom'))});break;
 case 'easy':case 'easyPrivacy':
  $('feeds').value=[...new Set([...val('feeds').split('\n').filter(Boolean),'https://easylist.to/easylist/'+(a==='easy'?'easylist':'easyprivacy')+'.txt'])].join('\n');break;
 case 'lists':send('protection',{op:'lists',value:val('feeds')});break;
 case 'proxyWindow':send('protection',{op:'route',value:val('proxy')});break;
 // The onion is an on/off switch: it opens a Tor window, or closes it when one is open.
 case 'torWindow':
  if(opt.tor===false&&!state.tor?.open){notice('Tor is off. Turn it on in Settings > Privacy & security.');break}
  send('protection',{op:'route',value:'socks5://127.0.0.1:9050',tor:true});break;
 case 'once':send('protection',{op:'once',...insecureRequest});dismiss();break;
 default:return false;
 }
 return true
}
Object.assign(names,{profiles:'Profiles & backup'});
const offer=document.createElement('div');offer.id='loginOffer';offer.hidden=true;
offer.style.cssText='position:absolute;right:150px;max-width:calc(100% - 168px);overflow-wrap:anywhere;top:4px;background:#141a17;z-index:12;border:1px solid var(--accent);border-radius:10px;padding:4px';
$('app').append(offer);
// Paywall prompt: shown when a page looks paywalled. Archive.is opens in a new tab and searches for snapshots.
const paywallBar=document.createElement('div');paywallBar.id='paywallOffer';paywallBar.hidden=true;paywallBar.setAttribute('role','status');
paywallBar.style.cssText='position:absolute;left:50%;transform:translateX(-50%);top:4px;max-width:calc(100% - 320px);overflow-wrap:anywhere;background:#141a17;z-index:12;border:1px solid var(--accent);border-radius:10px;padding:4px 6px;display:flex;align-items:center;gap:6px';
const paywallSeen=new Set();
$('app').append(paywallBar);
names.archive='Open in Archive.is';
names.reader='Reader mode';
function featurePanel(){
 if(panel==='extensions')return extensionsBody();
 if(panel==='onetab'){if(!state.privateMode)send('oneTab',{op:'list'});return oneTabBody()}
 if(panel==='reader')return '<div class="toolbar">'+button('speak','Read aloud','id="narrate" disabled')+button('silence','Stop')+'<label'+hintAttr('readRate')+'>Voice speed <input type="range" id="readRate" min="-5" max="5" value="0"></label></div><section id="articleText" style="white-space:pre-wrap;user-select:text;overflow-wrap:anywhere;max-width:68ch;margin:24px auto;line-height:1.75;font-size:1.2em;background:var(--bg);color:var(--text);padding:24px;border-top:2px solid var(--accent)">Open a readable HTTPS article to view its text here.</section>';
 if(state.privateMode&&['spaces','profiles'].includes(panel))return '<p>Open a regular tab to manage persistent windows and backups.</p>';
 if(panel==='spaces'){
  send('workspace',{op:'list'});
  return '<p>Save regular windows and their tabs, groups, pins and containers. Restore opens new windows. Enable Restore session in Settings for automatic recovery every 30 seconds.</p><div class="line"><input id="workspaceName" maxlength="48" placeholder="Workspace name">'+button('workspace','Save all windows','data-op="save"')+'</div><div id="spaces"></div>';
 }
 if(panel==='palette'){
  setTimeout(()=>$('paletteQuery')?.focus(),0);
  return '<input id="paletteQuery" placeholder="Find a tab, bookmark, history item or command" autocomplete="off"><p>↑ ↓ to select · Enter to open · Esc to close</p><div id="results"></div>';
 }
 if(panel==='profiles')return '<h3>Container windows</h3><p>Each container keeps separate cookies and web storage. Bookmarks, history, settings and your vault are shared.</p><div class="line">'+['Personal','Work','Shopping'].map((n,i)=>button('container',n,'data-value="'+n+'" style="border-color:'+['#6bff87','#56b8ff','#ffba63'][i]+'"')).join('')+'</div><h3>Encrypted profile backup</h3><p>Save bookmarks, tiles, themes and portable settings. The password vault has its own backup. Select a local or OneDrive folder to sync every 30 seconds until this window closes or locks. An existing file prompts you to restore first.</p><div class="toolbar">'+[['export','Export'],['import','Restore'],['sync','Sync folder'],['stop','Stop sync']].map(([op,label])=>button('profileSync',label,'data-op="'+op+'"')+ (op==='sync'?button('profileSync','Review incoming changes','data-op="review"'):'')).join('')+'</div><p id="syncStatus">'+(state.pendingSync?'Sync paused. Review incoming changes or stop sync.':state.syncing?'Sync active':'Sync off')+'</p>';
 if(panel==='insecure')return '<h3>Secure connection unavailable</h3><p>'+esc(new URL(insecureRequest.value).host)+' did not accept the HTTPS connection. Anyone on the network could read or change an HTTP page. This exception lasts until this tab leaves the same HTTP origin. Avoid entering personal information.</p><div class="line">'+button('home','Return to dashboard','class="primary"')+button('once','Proceed once over HTTP')+'</div>';
 return '';
}
names.insecure='Connection warning';
function featureMessage(m){
 switch(m.kind){
 case 'article':
  if(panel==='reader'&&$('articleText')){
   $('narrate').disabled=false;
   $('articleText').style.filter=filters[visual.shader]||'none';
   $('articleText').textContent=m.title+'\n'+m.site+'\n\n'+m.body;
  }break;
 case 'speechEnd':if($('narrate'))$('narrate').disabled=false;break;
 case 'spaces':if($('spaces'))$('spaces').innerHTML=m.items.map(w=>row(w.name,w.windows+' windows · '+w.tabs+' tabs',['restore','remove'].map(op=>button('workspace',op==='restore'?'Restore':'Delete','data-op="'+op+'" data-name="'+esc(w.name)+'"')).join(''))).join('')||'<p>No saved workspaces</p>';break;
 case 'palette':
  choices=[...m.tabs.map(x=>({label:x.title,hint:'Tab · '+[x.container,x.group,x.url].filter(Boolean).join(' · '),tab:x})),
   ...m.commands.filter(x=>x!=='palette'&&(x!=='archive'||/^https:/i.test(tab.url||''))).map(action=>({label:names[action]||action,hint:'Command · '+action,action})),
   ...[...m.marks,...m.history].map(x=>({label:x.title||x.url,hint:(x.folder?'Bookmark':'History')+' · '+x.url,url:x.url}))];
  paletteResults();break;
 case 'insecure':if(m.id===state.active){insecureRequest={value:m.value,id:m.id};show('insecure')}break;
 case 'protection':if($('privacyBody'))$('privacyBody').innerHTML=privacyBody(m);break;
 case 'blocked':
  if($('blockLog')){
   $('siteCount').textContent=m.host+' · '+m.count+' blocked in this tab';
   $('blockLog').innerHTML=m.items.map(esc).join('<br>')||'No recent blocks';
  }break;
 case 'vault':
  if(pendingFill&&panel==='vault'&&$('filter')){
   $('filter').value=pendingFill;renderList();pendingFill=null
  }break;
 case 'paywall':
  if(String(m.id)!==String(state.active)||paywallSeen.has(m.url)||state.locked)break;
  paywallBar.dataset.url=m.url;paywallBar.dataset.id=m.id;
  paywallBar.innerHTML='<span>This page looks paywalled. Open in Archive.is?</span>'+button('archive','Open in Archive.is','class="primary" data-url="'+esc(m.url)+'"')+button('hidePaywall','Dismiss');
  paywallBar.hidden=false;break;
 case 'fillChoose':
  pendingFill=m.domain;show('vault');break;
 case 'fillOffer':case 'saveOffer':
  offer.dataset.site=m.site;offer.dataset.action=m.kind;offer.dataset.domain=m.domain||'';
  offer.innerHTML=button(m.kind==='fillOffer'?'fillOffer':'saveSubmitted',(m.kind==='fillOffer'?'Fill login for ':'Save login for ')+m.site+'?')+button('hideOffer','Dismiss');offer.hidden=false;offer.dataset.id=state.active;break;
 case 'state':
  if(state.locked||state.privateMode||String(state.active)!==offer.dataset.id||offer.dataset.action==='fillOffer'&&state.site!==offer.dataset.site)offer.hidden=true;
  if(state.locked||String(state.active)!==paywallBar.dataset.id||(state.tabs.find(t=>t.id===state.active)||{}).url!==paywallBar.dataset.url)paywallBar.hidden=true;
  if(state.locked||state.privateMode){pendingFill=null;choices=[];results=[]}
  if(panel==='security'&&$('siteSave')&&$('siteSave').dataset.site!==state.site)show('security');
  if($('syncStatus'))$('syncStatus').textContent=state.pendingSync?'Sync paused. Review incoming changes or stop sync.':state.syncing?'Sync active':'Sync off';
  $('url').classList.toggle('insecure',tab.url?.startsWith('http:'));break;
 }
}
window.chrome.webview.addEventListener('message',e=>featureMessage(e.data));
Object.assign(names,{palette:'Command palette',spaces:'Workspaces',new:'New tab',close:'Close tab',reopen:'Reopen closed tab',privateTab:'New private tab',private:'Private window',window:'New window',focus:'Focus address',reload:'Reload',back:'Back',forward:'Forward',fullscreen:'Fullscreen'});
const collapsed=new Set();
function groupedTabs(renderTab){
 const seen=new Set();
 return state.tabs.map((t,i)=>{
  if(!t.group)return renderTab(t,i);
  const key=t.group;
  if(seen.has(key))return '';
  seen.add(key);
  const members=state.tabs.map((v,j)=>[v,j]).filter(([v])=>v.group===key);
  const hue=Array.from(key).reduce((n,c)=>(n*31+c.charCodeAt(0))%360,0);
  return button('collapse',(collapsed.has(key)?'▸ ':'▾ ')+key+' '+members.length,'data-group="'+esc(key)+'" style="border-bottom:3px solid hsl('+hue+' 80% 65%);max-width:160px;overflow:hidden"')+
    members.filter(([x])=>!collapsed.has(key)||x.id===tab.id).map(([x,j])=>renderTab(x,j)).join('')
 }).join('')
}
let choices=[],results=[],cursor=0;
function fuzzy(query,source){
 const text=source.toLowerCase();
 if(!query)return 0;
 const exact=text.indexOf(query);
 if(exact>=0)return exact;
 let pos=-1;
 for(const c of query){pos=text.indexOf(c,pos+1);if(pos<0)return Infinity}
 return 10000+pos
}
function paletteResults(){
 if(!$('results'))return;
 const q=$('paletteQuery').value.trim().toLowerCase();
 results=choices.map(x=>[x,fuzzy(q,x.label+' '+x.hint)]).filter(x=>isFinite(x[1])).sort((a,b)=>a[1]-b[1]).slice(0,80).map(x=>x[0]);
 cursor=0;
 $('results').innerHTML=results.map((x,i)=>'<button data-a="pickResult" data-index="'+i+'" style="display:block;width:100%;text-align:left;white-space:normal;overflow-wrap:anywhere;margin:4px 0">'+esc(x.label)+'<small>'+esc(x.hint)+'</small></button>').join('')||'<p>No matches</p>';
 markResult()
}
function markResult(){
 all('#results button').forEach((b,i)=>{b.style.borderColor=i===cursor?'var(--accent)':'';if(i===cursor)b.scrollIntoView({block:'nearest'})})
}
function chooseResult(i){
 const x=results[i];if(!x)return;
 dismiss();
 if(x.tab)send('switchTab',{value:x.tab.windowId,id:x.tab.id});
 else if(x.action)dispatch(x.action);
 else go(x.url);
}
document.addEventListener('input',e=>{if(e.target.id==='paletteQuery')paletteResults()});
document.addEventListener('keydown',e=>{
 if(e.target.id!=='paletteQuery'||!results.length)return;
 if(e.key==='Enter'){e.preventDefault();chooseResult(cursor)}
 else if(['ArrowDown','ArrowUp'].includes(e.key)){e.preventDefault();cursor=(cursor+(e.key==='ArrowDown'?1:-1)+results.length)%results.length;markResult()}
});
// ---- Built-in extensions, AI Sidebar, OneTab and Weather ----
const builtIns=[
 ['extYoutubeAds','YouTube Ad Blocker & Auto-Skip','Strips YouTube ad payloads, blocks YouTube ad requests and presses Skip for you.'],
 ['extMediaAds','Streaming & Social Ad Blocker','Blocks ad and VAST endpoints on streaming and audio sites, skips or mutes ad breaks and hides sponsored social posts.'],
 ['extNativePip','Native-Controls Picture-in-Picture','Pop-out players keep the site\'s own controls with a small Return button. Off uses the classic Project-X control bar.'],
 ['extPaywallArchive','Paywall → Archive.is Prompt','Offers to open paywalled pages in Archive.is. Same as "Offer Archive.is on paywalled pages" in Settings.'],
 ['extVaultAutofill','Password Vault Autofill','Detects sign-in forms and offers one-click fill from your vault. Same as "Detect login forms" in Settings.'],
 ['extAiSidebar','AI Sidebar','Docked assistant beside the page. Uses Ollama or the provider and model you choose.'],
 ['extOneTab','OneTab Tab Collapse','Saves your open tabs into a list and closes them to free memory.'],
 ['extWeather','Weather Forecast Widget','Forecast card on the New Tab page from Open-Meteo. Never uses your location without you typing it.']];
for(const [k] of builtIns)defaults[k]=true;
Object.assign(defaults,{weatherCity:'',weatherUnit:'F',aiProvider:'Ollama',aiModel:''});
const extOn=k=>opt[k]!==false;
Object.assign(names,{aiSidebar:'Toggle AI Sidebar',oneTab:'Collapse tabs (OneTab)',oneTabList:'OneTab list',onetab:'OneTab'});
Object.assign(icons,{aiSidebar:'M3 4h18v16H3ZM15 4v16M6 9h6M6 13h6M18 8v2',oneTab:'M4 5h16M4 10h16M4 15h9M16 14l3 3-3 3',oneTabList:'M4 5h16M4 10h16M4 15h9M16 14l3 3-3 3'});
featureStyle.textContent+=`
input[role=switch]{appearance:none;width:40px;height:22px;min-width:40px;border-radius:11px;background:#ffffff26;position:relative;cursor:pointer;border:0;padding:0;margin:0;transition:background .15s}
input[role=switch]:before{content:"";position:absolute;top:3px;left:3px;width:16px;height:16px;border-radius:50%;background:#e8eeeb;transition:transform .15s}
input[role=switch]:checked{background:var(--accent)}
input[role=switch]:checked:before{transform:translateX(18px);background:#071608}
input[role=switch]:disabled{opacity:.4;cursor:default}
.extSwitch .grow small{white-space:normal}
#aiPanel{flex:0 0 360px;width:360px;display:flex;flex-direction:column;min-height:0;background:#0f1412;border-left:1px solid var(--line);color:var(--ink);user-select:text}
#aiPanel[hidden],#app.full #aiPanel{display:none!important}
#app[data-rail="Right"] #rail{order:-2}
#app[data-rail="Right"] #aiPanel{order:-1;border-left:0;border-right:1px solid var(--line)}
#aiPanel header{display:flex;align-items:center;gap:6px;padding:8px 8px 6px 14px;border-bottom:1px solid var(--line)}
#aiPanel header b{flex:1;font-size:14px}
#aiPanel header small{color:var(--grey);font-size:11px;max-width:150px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
#aiPanel header button{padding:5px 8px}
.aiChips{display:flex;flex-wrap:wrap;gap:6px;padding:8px 10px}
.aiChips button{font-size:12px;padding:5px 10px;border:1px solid #ffffff1f;border-radius:14px;background:#ffffff08}
#aiConfig{padding:4px 12px 10px;border-bottom:1px solid var(--line);display:flex;flex-direction:column;gap:6px}
#aiConfig[hidden]{display:none}
#aiConfig input,#aiConfig select{width:100%;padding:7px 9px}
#aiLog{flex:1;overflow:auto;padding:8px 12px;display:flex;flex-direction:column;gap:8px}
.aiMsg{white-space:pre-wrap;overflow-wrap:anywhere;line-height:1.5;padding:8px 10px;border-radius:10px;font-size:13px}
.aiMsg.user{align-self:flex-end;background:color-mix(in srgb,var(--accent) 16%,#101513);max-width:90%}
.aiMsg.bot{background:#ffffff09;border:1px solid #ffffff10}
.aiMsg.error{border-color:#ff7b7b55;color:#ffb3b3}
.aiMsg.pending{color:var(--grey);font-style:italic}
.aiInput{padding:8px 10px 10px;border-top:1px solid var(--line);display:flex;flex-direction:column;gap:6px}
.aiInput textarea{width:100%;resize:none;padding:8px 10px}
.aiInput label{display:flex;align-items:center;gap:7px;font-size:12px;color:var(--grey)}
.aiInput .line{justify-content:flex-end}
#weather{margin-top:22px;width:min(92%,440px);background:linear-gradient(140deg,#ffffff0d,transparent),#101513e6;border:1px solid #ffffff1c;border-radius:16px;padding:12px 14px;backdrop-filter:blur(18px);color:#eef5f2}
#weather[hidden]{display:none}
#weather .wxHead{display:flex;justify-content:space-between;align-items:center;gap:6px}
#weather .wxHead b{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
#weather .wxHead button{padding:4px 7px;font-size:12px}
#weather .wxNow{display:flex;align-items:center;gap:12px;margin:6px 0 8px}
#weather .wxIcon{font-size:34px;line-height:1}
#weather .wxTemp{font-size:34px;font-weight:600}
#weather .wxNow small{display:block;color:#a9b5af}
#weather .wxDays{display:flex;gap:4px;border-top:1px solid #ffffff12;padding-top:8px}
#weather .wxDays div{display:flex;flex-direction:column;align-items:center;flex:1;font-size:12px;gap:1px}
#weather .wxDays small{color:#a9b5af}
#weather form{display:flex;gap:6px;margin:8px 0 4px}
#weather form input{flex:1;padding:8px 10px}
.oneTabGroup{margin:10px 0}
.oneTabGroup .oneTabTitle{flex:1;min-width:120px;padding:6px 9px;font-weight:600}
.oneTabItem{gap:6px!important;margin:2px 0!important}
.oneTabItem .oneTabLink{flex:1;min-width:0;justify-content:flex-start;text-align:left;background:transparent!important;border:0!important;padding:5px 6px}
.oneTabItem .oneTabLink svg,.oneTabItem .oneTabLink .otIcon{width:18px;height:18px;flex:0 0 18px}
.otIcon{display:grid;place-content:center;border-radius:4px;background:#ffffff14;color:var(--accent);font-size:11px}
`;
// Settings > Extensions: built-in switches above the unpacked Chromium extensions.
function extensionsBody(){
 const locked=state.privateMode;
 return '<h3>Built-in Extensions</h3><p>Turn Project-X features on or off. Changes apply right away'+(locked?'. Open a regular tab to change them.':'.')+'</p><div id="builtinExts">'+
  builtIns.map(([k,label,sub])=>'<label class="setting extSwitch"><span class="grow"><b>'+esc(label)+'</b><small>'+esc(sub)+'</small></span><input type="checkbox" role="switch" data-ext="'+k+'" aria-label="'+esc(label)+'" '+(extOn(k)?'checked':'')+(locked?' disabled':'')+'></label>').join('')+
  '</div><h3>Unpacked Chromium extensions</h3><div class="line">'+button('install','Install from folder')+button('settings','Preferences')+'</div><p>'+(opt.extensions?'Only install unpacked extensions you trust. WebView2 has no extension toolbar, so use Open popup for an extension\'s toolbar settings.':'Turn on "Enable unpacked extensions" in Settings (Standard mode) and restart first.')+'</p><div id="exts"></div>';
}
function patchOptions(values){
 Object.assign(opt,values);
 if(draft&&typeof draft==='object')Object.assign(draft,values);
 renderTools(panel==='tabs'||panel==='mods'?draft:opt);
 applyBuiltIns();
}
function setExt(k,on){
 const patch={[k]:on};
 if(k==='extPaywallArchive')patch.paywall=on;
 if(k==='extVaultAutofill')patch.detect=on;
 patchOptions(patch);
 send('builtinExt',{value:k,on});
}
function applyBuiltIns(){
 if(!extOn('extAiSidebar')&&aiOpen)aiToggle(false);
 if(!extOn('extPaywallArchive'))paywallBar.hidden=true;
 if(!extOn('extVaultAutofill')&&offer.dataset.action==='fillOffer')offer.hidden=true;
 for(const box of all('[data-ext]'))box.checked=extOn(box.dataset.ext);
 aiRenderConfig();renderWeather();
}
document.addEventListener('change',e=>{
 if(e.target.id==='torSwitch'){const on=e.target.checked;patchOptions({tor:on});send('tor',{on});return}
 const k=e.target.dataset?.ext;
 if(k){
  if(state.privateMode){e.target.checked=extOn(k);notice('Unavailable in a private tab.');return}
  setExt(k,e.target.checked);return
 }
 if(e.target.classList?.contains('oneTabTitle'))send('oneTab',{op:'rename',group:e.target.dataset.group,value:e.target.value});
});

// AI Sidebar: docked beside the page. The host shrinks the page viewport while it is open.
const aiProviders=['Ollama','OpenAI','xAI / Grok','Anthropic / Claude','Cursor Cloud Agent'];
const aiPanel=document.createElement('section');aiPanel.id='aiPanel';aiPanel.hidden=true;aiPanel.setAttribute('aria-label','AI Sidebar');
const aiHint='<p class="aiHint">Ask about this page or anything else. Quick actions read the active tab. Page text is sent only to the provider you choose.</p>';
aiPanel.innerHTML='<header><b>AI Sidebar</b><small id="aiModelLabel"></small>'+button('aiSettings','⚙','title="Model settings" aria-label="AI model settings"')+button('aiClose','✕','title="Close AI Sidebar" aria-label="Close AI Sidebar"')+'</header>'+
 '<div class="aiChips">'+button('aiQuick','Summarize page','data-op="summarize"')+button('aiQuick','Explain selection','data-op="explain"')+button('aiQuick','Key points','data-op="keypoints"')+'</div>'+
 '<div id="aiConfig" hidden><select id="aiProvider" aria-label="AI provider">'+aiProviders.map(p=>'<option>'+esc(p)+'</option>').join('')+'</select><input id="aiModel" list="aiModels" maxlength="150" placeholder="Model or agent ID" aria-label="Model"><datalist id="aiModels"></datalist><input id="aiKey" type="password" autocomplete="off" placeholder="Session API key (never saved)" aria-label="Session API key"><div class="line">'+button('aiSave','Save','class="primary"')+'</div><small id="aiConfigNote">Ollama runs locally. Cloud providers ask before each request; keys stay in memory until this window closes.</small></div>'+
 '<div id="aiLog" role="log" aria-live="polite">'+aiHint+'</div>'+
 '<div class="aiInput"><label><input type="checkbox" id="aiPage"> Include page text</label><textarea id="aiPrompt" rows="3" maxlength="4000" placeholder="Ask anything (Enter to send, Shift+Enter for a new line)"></textarea><div class="line">'+button('aiClear','Clear chat')+button('aiSend','Send','class="primary"')+'</div></div>';
$('desk').append(aiPanel);
let aiOpen=false,aiBusy=false,aiHasKey=false;
function aiToggle(force){
 const on=force??!aiOpen;
 if(on&&!extOn('extAiSidebar')){notice('AI Sidebar is off. Turn it on in Settings > Extensions.');return}
 if(on&&state.locked)return;
 aiOpen=on;aiPanel.hidden=!on;
 if(on){
  aiRenderConfig();$('aiPage').checked=false;
  if(!aiPanel.dataset.asked){aiPanel.dataset.asked='1';send('ai',{op:'models'})}
  setTimeout(()=>$('aiPrompt')?.focus(),0);
 }
 bounds();
}
function aiRenderConfig(){
 const provider=aiProviders.includes(opt.aiProvider)?opt.aiProvider:'Ollama';
 if(document.activeElement!==$('aiProvider'))$('aiProvider').value=provider;
 if(document.activeElement!==$('aiModel'))$('aiModel').value=opt.aiModel||'';
 $('aiKey').hidden=$('aiProvider').value==='Ollama';
 $('aiModelLabel').textContent=(opt.aiModel?opt.aiModel+' · ':'')+provider.replace(' Cloud Agent','');
}
function aiAdd(role,text,extra=''){
 const hint=$('aiLog').querySelector('.aiHint');if(hint)hint.remove();
 const item=document.createElement('div');item.className='aiMsg '+role+(extra?' '+extra:'');item.textContent=text;
 $('aiLog').append(item);$('aiLog').scrollTop=$('aiLog').scrollHeight;return item;
}
function aiAsk(action){
 if(aiBusy){notice('AI Sidebar is still answering.');return}
 const prompt=$('aiPrompt').value.trim();
 if(action==='chat'&&!prompt)return;
 const label=action==='chat'?prompt:({summarize:'Summarize page',explain:'Explain selection',keypoints:'Key points'})[action]+(prompt?': '+prompt:'');
 aiAdd('user',label);$('aiPrompt').value='';
 aiBusy=true;aiAdd('bot','Thinking…','pending');
 send('ai',{op:'ask',action,prompt,page:$('aiPage').checked});
}
function aiDone(text,error){
 aiBusy=false;
 for(const p of all('#aiLog .pending'))p.remove();
 aiAdd('bot',text,error?'error':'');
}
document.addEventListener('keydown',e=>{
 if(e.target.id==='aiPrompt'&&e.key==='Enter'&&!e.shiftKey){e.preventDefault();aiAsk('chat')}
 if(e.target.id==='weatherCity'&&e.key==='Escape'&&opt.weatherCity){weatherEditing=false;renderWeather()}
});
document.addEventListener('change',e=>{if(e.target.id==='aiProvider')$('aiKey').hidden=e.target.value==='Ollama'});

// OneTab: collapse tabs into saved groups and restore them later.
let oneTabGroups=[];
function oneTabBody(){
 if(state.privateMode)return '<p>Open a regular tab to use OneTab.</p>';
 return '<div class="toolbar">'+button('oneTab','Collapse open tabs','class="primary"')+'</div><p>Collapsing saves every regular, unpinned tab in this window into a group and closes them to free memory. Click a tab to restore it. Locked groups stay after restoring.</p><div id="oneTabGroups">'+oneTabGroupsHtml()+'</div>';
}
function oneTabGroupsHtml(){
 const logo=url=>{try{return platformMark(url)?sidebarLogo(url):'<b class="otIcon">'+esc((new URL(url).hostname.replace(/^www\./,'')[0]||'?').toUpperCase())+'</b>'}catch{return '<b class="otIcon">?</b>'}};
 return oneTabGroups.map(g=>{
  const data='data-group="'+esc(g.id)+'"';
  return '<div class="box oneTabGroup" '+data+'><div class="line"><input class="oneTabTitle" '+data+' maxlength="80" placeholder="Untitled group" aria-label="Group title" value="'+esc(g.title)+'"><small>'+g.tabs.length+' tab'+(g.tabs.length===1?'':'s')+' · '+esc(new Date(g.when).toLocaleString())+(g.locked?' · 🔒 Locked':'')+'</small></div>'+
  '<div class="toolbar">'+button('oneTabRestoreAll','Restore all',data)+button('oneTabLock',g.locked?'Unlock':'Lock',data)+button('oneTabDelete','Delete group',data+(g.locked?' disabled title="Unlock to delete"':''))+'</div>'+
  g.tabs.map((t,i)=>'<div class="line oneTabItem"><button class="oneTabLink" data-a="oneTabRestore" '+data+' data-index="'+i+'" title="Restore '+esc(t.url)+'">'+logo(t.url)+'<span class="grow"><b>'+esc(t.title||t.url)+'</b><small>'+esc(t.url)+'</small></span></button>'+button('oneTabRemove','×',data+' data-index="'+i+'" aria-label="Remove '+esc(t.title||t.url)+'"')+'</div>').join('')+'</div>'
 }).join('')||'<p>No saved tabs yet. Collapse your tabs to save them here.</p>';
}
function renderOneTab(){if($('oneTabGroups'))$('oneTabGroups').innerHTML=oneTabGroupsHtml()}

// Weather card on the New Tab dashboard. The host fetches Open-Meteo with caching; nothing is located automatically.
const weatherCard=document.createElement('div');weatherCard.id='weather';weatherCard.hidden=true;weatherCard.setAttribute('aria-label','Weather');
$('home').insertBefore(weatherCard,$('privacyHint'));
let weatherData=null,weatherEditing=false,weatherAsked=0,weatherFor='';
const wmo=(c,day=true)=>c<=1&&!day?['🌙',c?'Mostly clear':'Clear']:c===0?['☀️','Clear']:c<=2?['🌤️','Partly cloudy']:c===3?['☁️','Overcast']:c<=48?['🌫️','Fog']:c<=57?['🌦️','Drizzle']:c<=67?['🌧️','Rain']:c<=77?['🌨️','Snow']:c<=82?['🌧️','Rain showers']:c<=86?['🌨️','Snow showers']:['⛈️','Thunderstorm'];
function weatherVisible(){return extOn('extWeather')&&!state.privateMode&&!state.locked&&!state.route&&opt.mode!=='Lockdown'&&opt.mode!=='Hardened'}
function weatherRequest(force){
 if(!weatherVisible()||tab.url||!opt.weatherCity)return;
 const key=opt.weatherCity+'|'+opt.weatherUnit;
 if(!force&&weatherFor===key&&Date.now()-weatherAsked<60000)return;
 weatherFor=key;weatherAsked=Date.now();
 send('weather',{op:force==='refresh'?'refresh':'get'});
}
let weatherHtml='';
function setWeather(html){if(html!==weatherHtml||weatherCard.innerHTML===''){weatherHtml=html;weatherCard.innerHTML=html}}
function renderWeather(){
 const visible=weatherVisible();
 weatherCard.hidden=!visible;
 if(!visible){weatherHtml='';return}
 const city=opt.weatherCity||'',unit=opt.weatherUnit==='C'?'C':'F';
 if(!city||weatherEditing){
  setWeather('<div class="wxHead"><b>Weather</b></div><form id="weatherForm"><input id="weatherCity" maxlength="80" placeholder="City or ZIP code" autocomplete="off" aria-label="Weather location" value="'+esc(city)+'"><button class="primary" type="submit">Set location</button>'+(city?button('weatherCancel','Cancel'):'')+'</form><small>Forecast by Open-Meteo. Your location is never detected automatically.</small>');
  return;
 }
 const d=weatherData;
 const head='<div class="wxHead"><b>📍 '+esc(d?.state==='ok'&&d.city===city?d.place:city)+'</b><span>'+button('weatherUnit','°'+(unit==='F'?'C':'F'),'title="Show °'+(unit==='F'?'C':'F')+'" aria-label="Switch to °'+(unit==='F'?'C':'F')+'"')+button('weatherEdit','✎','title="Change location" aria-label="Change weather location"')+button('weatherRefresh','↻','title="Refresh forecast" aria-label="Refresh forecast"')+'</span></div>';
 if(!d||d.city!==city||d.state==='ok'&&d.unit!==unit){setWeather(head+'<small>Loading forecast…</small>');return}
 if(d.state==='notfound'){setWeather(head+'<small>No place found for "'+esc(city)+'". Try a city name or ZIP code.</small>');return}
 if(d.state!=='ok'){setWeather(head+'<small>Forecast unavailable right now.</small>');return}
 const [glyph,label]=wmo(d.current.code,d.current.day),today=d.days[0];
 setWeather(head+'<div class="wxNow"><span class="wxIcon" aria-hidden="true">'+glyph+'</span><span class="wxTemp">'+d.current.temp+'°'+unit+'</span><div><b>'+esc(label)+'</b><small>Feels like '+d.current.feels+'°'+(today?' · H '+today.max+'° L '+today.min+'°':'')+'</small></div></div>'+
  '<div class="wxDays">'+d.days.map((x,i)=>'<div><small>'+(i?esc(new Date(x.date+'T12:00:00').toLocaleDateString(undefined,{weekday:'short'})):'Today')+'</small><span title="'+esc(wmo(x.code)[1])+'">'+wmo(x.code)[0]+'</span><b>'+x.max+'°</b><small>'+x.min+'°</small></div>').join('')+'</div>');
}
document.addEventListener('submit',e=>{
 if(e.target.id!=='weatherForm')return;
 e.preventDefault();
 const value=$('weatherCity').value.trim();
 if(!value){notice('Enter a city or ZIP code.');return}
 weatherEditing=false;weatherData=null;opt.weatherCity=value;if(draft)draft.weatherCity=value;
 renderWeather();weatherFor=value+'|'+opt.weatherUnit;weatherAsked=Date.now();
 send('weather',{op:'city',value});
});

function wave2Action(a,el){
 const group=el?.dataset.group,index=Number(el?.dataset.index);
 switch(a){
 case 'aiSidebar':aiToggle();break;
 case 'aiClose':aiToggle(false);break;
 case 'aiSettings':$('aiConfig').hidden=!$('aiConfig').hidden;aiRenderConfig();break;
 case 'aiQuick':aiAsk(el.dataset.op);break;
 case 'aiSend':aiAsk('chat');break;
 case 'aiClear':$('aiLog').innerHTML=aiHint;aiBusy=false;send('ai',{op:'clear'});break;
 case 'aiSave':{
  const provider=$('aiProvider').value,model=$('aiModel').value.trim(),key=$('aiKey').value;
  $('aiKey').value='';send('ai',{op:'config',provider,model,key});break
 }
 case 'oneTab':
  if(state.privateMode){notice('OneTab is unavailable in private tabs.');break}
  if(!extOn('extOneTab')){notice('OneTab is off. Turn it on in Settings > Extensions.');break}
  send('oneTab',{op:'collapse'});break;
 case 'oneTabList':if(state.privateMode){notice('OneTab is unavailable in private tabs.');break}show('onetab');break;
 case 'oneTabRestore':send('oneTab',{op:'restore',group,index});break;
 case 'oneTabRestoreAll':send('oneTab',{op:'restoreAll',group});dismiss();break;
 case 'oneTabRemove':send('oneTab',{op:'remove',group,index});break;
 case 'oneTabLock':send('oneTab',{op:'lock',group});break;
 case 'oneTabDelete':send('oneTab',{op:'delete',group});break;
 case 'weatherEdit':weatherEditing=true;renderWeather();setTimeout(()=>$('weatherCity')?.focus(),0);break;
 case 'weatherCancel':weatherEditing=false;renderWeather();break;
 case 'weatherUnit':{
  const unit=opt.weatherUnit==='C'?'F':'C';
  opt.weatherUnit=unit;if(draft)draft.weatherUnit=unit;renderWeather();
  weatherFor=opt.weatherCity+'|'+unit;weatherAsked=Date.now();
  send('weather',{op:'unit',value:unit});break
 }
 case 'weatherRefresh':weatherRequest('refresh');break;
 case 'extPopup':send('extensions',{op:'popup',value:el.dataset.value});break;
 case 'extLink':send('extensions',{op:'linkPopup',value:el.dataset.value});break;
 default:return false;
 }
 return true;
}
function wave2Message(m){
 switch(m.kind){
 case 'init':applyBuiltIns();weatherRequest();break;
 case 'optionPatch':patchOptions(m.values||{});break;
 case 'state':
  if(state.locked&&aiOpen)aiToggle(false);
  renderWeather();weatherRequest();break;
 case 'ai':
  if(m.op==='reply')aiDone(m.text,false);
  else if(m.op==='error')aiDone(m.text,true);
  else if(m.op==='cleared'){aiBusy=false;$('aiLog').innerHTML=aiHint}
  else if(m.op==='config'||m.op==='models'){
   aiHasKey=!!m.hasKey;opt.aiProvider=m.provider;opt.aiModel=m.model;
   if(m.op==='models'){
    $('aiModels').innerHTML=(m.items||[]).map(x=>'<option value="'+esc(x)+'">').join('');
    if(!m.model&&m.provider==='Ollama'&&m.items?.length&&!state.privateMode)send('ai',{op:'config',provider:'Ollama',model:m.items[0]});
   }else notice('AI Sidebar: '+(m.model||'no model')+' · '+m.provider+(m.provider!=='Ollama'?(m.hasKey?' · key set for this session':' · no key'):''));
   aiRenderConfig();
  }
  break;
 case 'oneTab':
  oneTabGroups=m.groups||[];
  if(m.open&&panel!=='onetab')show('onetab');else renderOneTab();
  break;
 case 'weather':
  if(m.state==='off'){weatherCard.hidden=true;break}
  weatherData=m;renderWeather();break;
 }
}
window.chrome.webview.addEventListener('message',e=>wave2Message(e.data));

// ---- Wave 4: Performance overlay, GX theme presets, Force Dark Mode and Release Calendar ----
Object.assign(defaults,{railPerf:true,railCalendar:true,forceDark:false,themeMode:'Dark',themePreset:'',calendarFeed:''});
Object.assign(names,{perf:'Performance (RAM cleaner & limiters)',calendar:'Release Calendar'});
Object.assign(icons,{perf:'M4 17a8 8 0 1 1 16 0M12 17l4-5M6.5 13h1m9 0h1M12 7v1M8 9l.7.7',calendar:'M4 5h16v15H4ZM4 10h16M8 3v4M16 3v4M8 14h3v3H8Z'});
// Background, accent, toolbar and second color. The host keeps the same table and applies it.
const gxPresets={'GX Classic':['#121019','#fa1e4e','#1c1a24','#ff7a90'],'Ultraviolet':['#0e0b1a','#8b5cff','#1a1430','#c58bff'],'Sub Zero':['#081420','#25d4ff','#10202e','#7ff0ff'],
 'Frutti Di Mare':['#08171a','#ff7d5c','#11272b','#22e0c3'],'Purple Haze':['#140b1c','#d36bff','#22142e','#ff8be0'],'Vaporwave':['#120a1f','#ff4fd8','#1e1233','#33e1ff']};
featureStyle.textContent+=`
.gx{border-bottom:1px solid var(--line);padding-bottom:14px;margin-bottom:6px}
.gxGrid{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:10px;margin:8px 0 12px}
.gxCard{display:flex!important;flex-direction:column;align-items:stretch!important;gap:8px;padding:10px!important;border-radius:10px!important;background:linear-gradient(150deg,var(--gs),var(--gb))!important;border:1px solid #ffffff1a!important;color:#f2f2f2!important;text-align:left;min-width:0}
.gxCard:hover,.gxCard.on{border-color:var(--ga)!important;box-shadow:0 0 0 1px var(--ga),0 0 16px color-mix(in srgb,var(--ga) 35%,transparent)}
.gxCard span{font-weight:600;font-size:13px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.gxSwatch{display:flex;height:34px;border-radius:7px;overflow:hidden;border:1px solid #ffffff14}
.gxSwatch b{flex:1}
.gxSwatch b:nth-child(1){background:var(--gb)}.gxSwatch b:nth-child(2){background:var(--gs)}.gxSwatch b:nth-child(3){background:var(--ga);flex:1.4}.gxSwatch b:nth-child(4){background:var(--g2)}
.gxSeg{display:flex;border:1px solid #ffffff1f;border-radius:9px;overflow:hidden;margin:4px 0 10px}
.gxSeg button{flex:1;justify-content:center!important;border:0!important;border-radius:0!important;padding:8px!important;background:#ffffff08!important}
.gxSeg button[aria-checked=true]{background:var(--accent)!important;color:#0b0b0f!important;font-weight:600}
#sidebarTools .line input{flex:1;min-width:160px}
`;
function themeModeAdjust(v){
 const mode=['Light','Auto','Dark'].includes(v.themeMode)?v.themeMode:'Dark';
 const light=mode==='Light'||(mode==='Auto'&&matchMedia('(prefers-color-scheme: light)').matches);
 if(light){v.bg='#dedfe6';v.text='#141414'}
 document.documentElement.dataset.mode=light?'light':'dark';
}
matchMedia('(prefers-color-scheme: light)').addEventListener('change',()=>{const o=panel==='appearance'||panel==='mods'?draft:opt;if(o.themeMode==='Auto')apply(o)});
function railUtilities(){
 return ['history','downloads','settings',...(opt.railPerf!==false?['perf']:[]),...(opt.railCalendar!==false?['calendar']:[]),'clear','shaders','mods'];
}
function darkSiteValue(){const v=(opt.darkSites||{})[state.site];return v===true?'on':v===false?'off':'default'}
function gxBody(){
 const mode=['Light','Auto','Dark'].includes(opt.themeMode)?opt.themeMode:'Dark';
 return '<section id="gxThemes" class="gx"><h3>Design customization</h3><div class="gxGrid">'+Object.entries(gxPresets).map(([n,c])=>
  '<button type="button" class="gxCard'+(opt.themePreset===n?' on':'')+'" data-a="gxTheme" data-name="'+esc(n)+'" aria-pressed="'+(opt.themePreset===n)+'" style="--gb:'+c[0]+';--ga:'+c[1]+';--gs:'+c[2]+';--g2:'+c[3]+'"><i class="gxSwatch"><b></b><b></b><b></b><b></b></i><span>'+esc(n)+'</span></button>').join('')+'</div>'+
  '<div class="gxSeg" role="radiogroup" aria-label="Theme mode">'+['Light','Auto','Dark'].map(m=>'<button type="button" role="radio" data-a="gxMode" data-value="'+m+'" aria-checked="'+(mode===m)+'">'+m+'</button>').join('')+'</div>'+
  '<label class="setting extSwitch"><span class="grow"><b>Force Dark Mode</b><small>Darkens every web page with Chromium\'s automatic dark mode. A choice for the current site overrides it.</small></span><input type="checkbox" role="switch" id="forceDark" data-w4="forceDark" aria-label="Force Dark Mode" '+(opt.forceDark?'checked':'')+'></label>'+
  (state.site&&!state.privateMode?'<label class="setting"><span>Dark mode on '+esc(state.site.replace(/^https:\/\//,''))+'</span><select id="darkSite" data-w4site="1">'+[['default','Follow Force Dark Mode'],['on','Always dark'],['off','Never dark']].map(([v,l])=>'<option value="'+v+'" '+(darkSiteValue()===v?'selected':'')+'>'+l+'</option>').join('')+'</select></label>':'')+
  '</section>';
}
function sidebarToolsBody(){
 return '<section id="sidebarTools"><h3>Sidebar tools</h3><p>Panels open as a floating overlay over the left edge of the page, sized to their content. The page never moves.</p>'+
  '<label class="setting extSwitch"><span class="grow"><b>Performance</b><small>RAM Cleaner with RAM, CPU and network limiters and live gauges.</small></span><input type="checkbox" role="switch" id="railPerf" data-w4="railPerf" aria-label="Performance sidebar icon" '+(opt.railPerf!==false?'checked':'')+'></label>'+
  '<label class="setting extSwitch"><span class="grow"><b>Release Calendar</b><small>Upcoming game releases. Off in private tabs, Lockdown, Hardened and Tor windows.</small></span><input type="checkbox" role="switch" id="railCalendar" data-w4="railCalendar" aria-label="Release Calendar sidebar icon" '+(opt.railCalendar!==false?'checked':'')+'></label>'+
  '<h3><label for="calendarFeed">Release feed (optional)</label></h3><div class="line"><input id="calendarFeed" maxlength="500" placeholder="https://example.com/releases.json" value="'+esc(opt.calendarFeed||'')+'">'+button('calendarFeedSave','Save feed')+'</div>'+
  '<small>JSON list of {title, date (YYYY-MM-DD), platform}. Fetched with a 10 second limit; the curated list is used when offline.</small></section>';
}
function refreshGx(){const box=$('gxThemes');if(box)box.outerHTML=gxBody()}
function wave4Action(a,el){
 switch(a){
 case 'perf':case 'ram':if(panel)dismiss();send('sidebarPanel',{value:'perf'});break;
 case 'calendar':if(panel)dismiss();send('sidebarPanel',{value:'calendar'});break;
 case 'gxTheme':
  if(state.privateMode){notice('Open a regular tab to change themes.');break}
  if(gxPresets[el.dataset.name])send('feature',{key:'themePreset',value:el.dataset.name});break;
 case 'gxMode':
  if(state.privateMode){notice('Open a regular tab to change themes.');break}
  send('feature',{key:'themeMode',value:el.dataset.value});break;
 case 'calendarFeedSave':
  if(state.privateMode){notice('Unavailable in a private tab.');break}
  send('feature',{key:'calendarFeed',value:($('calendarFeed')?.value||'').trim()});break;
 default:return false;
 }
 return true;
}
document.addEventListener('change',e=>{
 const t=e.target,k=t.dataset?.w4;
 if(k){
  if(state.privateMode){t.checked=k==='forceDark'?!!opt[k]:opt[k]!==false;notice('Unavailable in a private tab.');return}
  send('feature',{key:k,value:t.checked});return
 }
 if(t.dataset?.w4site&&!state.privateMode)send('feature',{key:'darkSite',value:t.value});
});
const wave4Keys=['bg','accent','surface','second','text','rgb','effect','themeMode','themePreset'];
window.chrome.webview.addEventListener('message',e=>{
 const m=e.data;
 if(m.kind!=='optionPatch')return;
 const v=m.values||{};
 if(wave4Keys.some(k=>k in v)){apply(panel==='appearance'||panel==='mods'?draft:opt);refreshGx()}
 if('forceDark' in v||'darkSites' in v)refreshGx();
 if('railPerf' in v||'railCalendar' in v){rail();refreshSidebarIcons();for(const k of ['railPerf','railCalendar'])if($(k))$(k).checked=opt[k]!==false}
 if('calendarFeed' in v){if($('calendarFeed'))$('calendarFeed').value=opt.calendarFeed||'';notice(opt.calendarFeed?'Release feed saved':'Release feed cleared')}
});

// Wave 8b: keep the trims fitted when tiles, quick links or the weather card change size, position or content.
// Per-frame measuring stays here; the thickness caps come from project_x_core (LIGHT_CAPS).
const trimObserved=new Set();
let trimRepaintQueued=false;
function trimTargets(){
 const list=[document.querySelector('#home .search'),$('weather'),$('home'),$('tiles'),$('quick')];
 for(const el of all('#tiles .tile,#quick button,#left button,#tools button'))list.push(el);
 return list.filter(Boolean);
}
function repaintTrimNow(){
 trimRepaintQueued=false;
 const c=$('trim');if(!c)return;
 const w=innerWidth,h=innerHeight;
 if(c.width!==w||c.height!==h){c.width=w;c.height=h}
 const v=visual;
 paintTrim(c.getContext('2d'),w,h,v,v.motion?performance.now()/1000:0);
}
function scheduleTrimRepaint(){if(!trimRepaintQueued){trimRepaintQueued=true;queueMicrotask(repaintTrimNow)}}
const trimResize=typeof ResizeObserver==='function'?new ResizeObserver(()=>scheduleTrimRepaint()):null;
function syncTrimObservers(){
 const now=new Set(trimTargets());
 if(trimResize){
  for(const el of trimObserved)if(!now.has(el))trimResize.unobserve(el);
  for(const el of now)if(!trimObserved.has(el))trimResize.observe(el);
 }
 trimObserved.clear();for(const el of now)trimObserved.add(el);
 scheduleTrimRepaint();
}
if(typeof MutationObserver==='function'){
 const trimMutation=new MutationObserver(()=>syncTrimObservers());
 for(const id of ['tiles','quick','weather','home','left','tools']){const el=$(id);if(el)trimMutation.observe(el,{childList:true,subtree:true,attributes:true,attributeFilter:['hidden','style','class']})}
}
addEventListener('resize',()=>scheduleTrimRepaint());
$('home')?.addEventListener('scroll',()=>scheduleTrimRepaint(),{passive:true});
document.fonts?.ready?.then(()=>scheduleTrimRepaint());
syncTrimObservers();
