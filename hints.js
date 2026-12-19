// Hover hints for settings. HINTS maps a setting key to one sentence that says what it does.
// Self-explanatory on/off switches (Enable motion, Random starting image, Save history...) have no entry on purpose.
// Keys starting with "a:" belong to buttons and "o:" to the sidebar overlay's gauges.
// The hint texts live in project_x_core (hints.rs) and are injected by the host as window.PX_HINTS before this file runs.
const HINTS=window.PX_HINTS||{};
const hintText=k=>HINTS[k]||'';
const hintAttr=k=>{const h=HINTS[k];return h?' data-hint="'+h.replace(/&/g,'&amp;').replace(/"/g,'&quot;').replace(/</g,'&lt;')+'" title="'+h.replace(/&/g,'&amp;').replace(/"/g,'&quot;').replace(/</g,'&lt;')+'"':''};
(()=>{
 const style=document.createElement('style');
 style.textContent='#pxHint{position:fixed;z-index:99;max-width:300px;padding:7px 11px;border-radius:9px;border:1px solid var(--accent,#2cf91d);background:var(--panel,var(--surface,#161918));color:var(--ink,#f6f8f7);font:12px/1.45 "Segoe UI",sans-serif;box-shadow:0 8px 28px #000a,0 0 14px color-mix(in srgb,var(--accent,#2cf91d) 22%,transparent);pointer-events:none;opacity:0;transition:opacity .12s;overflow-wrap:anywhere}#pxHint.on{opacity:1}';
 document.head.append(style);
 let tip,current,saved='',timer=0;
 const bubble=()=>tip||(tip=Object.assign(document.createElement('div'),{id:'pxHint',role:'tooltip',hidden:true}),document.body.append(tip),tip);
 function hide(){
  clearTimeout(timer);
  if(current){if(saved)current.setAttribute('title',saved);current.removeAttribute('aria-describedby')}
  current=null;saved='';
  if(tip){tip.classList.remove('on');tip.hidden=true}
 }
 function show(el){
  if(!el.isConnected||el!==current)return;
  const t=bubble();
  t.textContent=el.dataset.hint;t.hidden=false;
  const r=el.getBoundingClientRect(),w=t.offsetWidth,h=t.offsetHeight;
  let x=Math.min(Math.max(8,r.left+12),innerWidth-w-8),y=r.bottom+8;
  if(y+h>innerHeight-8)y=Math.max(8,r.top-h-8);
  y=Math.min(Math.max(8,y),Math.max(8,innerHeight-h-8));
  t.style.left=x+'px';t.style.top=y+'px';
  el.setAttribute('aria-describedby','pxHint');
  t.getBoundingClientRect();t.classList.add('on');
 }
 function start(el,delay){
  if(el===current)return;
  hide();
  if(!el)return;
  current=el;
  // The native title is only the fallback; hide it while the styled hint is in charge so both never show.
  saved=el.getAttribute('title')||'';el.removeAttribute('title');
  if(delay)timer=setTimeout(()=>show(el),delay);else show(el);
 }
 const find=e=>e.target instanceof Element?e.target.closest('[data-hint]'):null;
 document.addEventListener('mouseover',e=>start(find(e),280));
 document.addEventListener('mouseout',e=>{if(current&&!current.contains(e.relatedTarget))hide()});
 document.addEventListener('focusin',e=>{if(e.target.matches?.(':focus-visible'))start(find(e),0)});
 document.addEventListener('focusout',hide);
 document.addEventListener('mousedown',hide,true);
 document.addEventListener('keydown',e=>{if(e.key==='Escape')hide()},true);
 document.addEventListener('scroll',hide,true);
 window.pxHideHint=hide;window.pxShowHint=el=>start(el,0);
})();
