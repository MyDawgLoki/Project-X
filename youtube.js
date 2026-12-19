(()=>{
 'use strict';
 if(window!==top || !(location.hostname==='youtube.com'||location.hostname.endsWith('.youtube.com')) ||
    EXCLUDED_HOSTS.includes(location.hostname))return;

 // Only remove explicit ad metadata. Keep playback, captions and stream descriptors intact.
 const AD_ARRAYS=['playerAds','adPlacements','adSlots','adBreaks'];
 const AD_PATTERN=/(adPlacements|adSlots|playerAds|adBreaks|adBreakHeartbeatParams)/;
 // Large payloads that never carry ad metadata are not walked.
 const SKIP_KEYS=new Set(['streamingData','captions','storyboards']);
 const MAX_DEPTH=32,MAX_NODES=60000;
 const nativeParse=JSON.parse;
 // Iterative walk with a visited set and depth/node limits: cycle-safe, no recursion, bounded cost.
 function clean(data){
   if(!data||typeof data!=='object')return data;
   try{
     const seen=new WeakSet(),stack=[data,0];
     let budget=MAX_NODES;
     while(stack.length&&budget-->0){
       const depth=stack.pop(),node=stack.pop();
       if(!node||typeof node!=='object'||seen.has(node))continue;
       seen.add(node);
       if(Array.isArray(node)){
         if(depth<MAX_DEPTH)for(const item of node)if(item&&typeof item==='object')stack.push(item,depth+1);
         continue;
       }
       const proto=Object.getPrototypeOf(node);
       if(proto!==Object.prototype&&proto!==null)continue;
       for(const key of AD_ARRAYS){
         if(Array.isArray(node[key])&&node[key].length)node[key]=[];
       }
       if(node.adBreakHeartbeatParams!==undefined)delete node.adBreakHeartbeatParams;
       if(depth>=MAX_DEPTH)continue;
       for(const key of Object.keys(node)){
         if(SKIP_KEYS.has(key)||AD_ARRAYS.includes(key))continue;
         const child=node[key];
         if(child&&typeof child==='object')stack.push(child,depth+1);
       }
     }
   }catch{}
   return data;
 }
 // Navigating between videos fetches new player responses without reloading the page.
 function playerRequest(url){
   try{
     const u=new URL(url,location.href);
     return (u.hostname==='youtube.com'||u.hostname.endsWith('.youtube.com')) &&
       ['/youtubei/v1/player','/youtubei/v1/next','/youtubei/v1/reel/reel_item_watch'].includes(u.pathname);
   }catch{return false}
 }
 function filter(data){
   return clean(data);
 }
 function filterText(text){
   if(typeof text!=='string'||!AD_PATTERN.test(text))return text;
   const prefix=text.match(/^\)\]\}'\s*/)?.[0]||'';
   try{return prefix+JSON.stringify(filter(nativeParse(text.slice(prefix.length))))}catch{return text}
 }
 // Match only player API reads. Other endpoints retain their native response and body.
 for(const method of ['json','text','arrayBuffer']){
   const read=Response.prototype[method];
   Response.prototype[method]=function(...args){
     const result=read.apply(this,args);
     if(!playerRequest(this.url))return result;
     if(method==='json')return result.then(filter);
     if(method==='text')return result.then(filterText);
     return result.then(bytes=>{
       const text=new TextDecoder().decode(bytes),filtered=filterText(text);
       return text===filtered?bytes:new TextEncoder().encode(filtered).buffer;
     });
   };
 }
 for(const prop of ['response','responseText']){
   const proto=XMLHttpRequest.prototype,desc=Object.getOwnPropertyDescriptor(proto,prop);
   if(!desc?.get||!desc.configurable)continue;
   Object.defineProperty(proto,prop,{...desc,get(){
     const result=desc.get.call(this);
     if(this.readyState!==4||!playerRequest(this.responseURL))return result;
     if(this.responseType==='json')return filter(result);
     return typeof result==='string'?filterText(result):result;
   }});
 }
 const key='ytInitialPlayerResponse';
 if(!Object.getOwnPropertyDescriptor(window,key)){
   let value;
   Object.defineProperty(window,key,{configurable:true,enumerable:true,get:()=>value,set:data=>{value=filter(data)}});
 }else filter(window[key]);

 // Inline and embedded player payloads are parsed by the page itself. Strings with no ad keys pay only the pattern test.
 JSON.parse=function parse(text,reviver){
   const result=nativeParse.apply(this,arguments);
   if(typeof text==='string'&&AD_PATTERN.test(text))clean(result);
   return result;
 };
 // Older watch pages hand the player a configuration whose arguments hold the player response.
 function cleanConfig(config){
   try{
     const args=config&&config.args;
     if(!args||typeof args!=='object')return config;
     for(const name of ['raw_player_response','player_response']){
       const value=args[name];
       if(typeof value==='string'){const text=filterText(value);if(text!==value)args[name]=text}
       else if(value&&typeof value==='object')clean(value);
     }
   }catch{}
   return config;
 }
 function hookPlayer(player){
   if(!player||typeof player!=='object')return player;
   try{
     const desc=Object.getOwnPropertyDescriptor(player,'config');
     if(desc&&(desc.get||desc.set||!desc.configurable)){cleanConfig(player.config);return player}
     let value=cleanConfig(player.config);
     Object.defineProperty(player,'config',{configurable:true,enumerable:true,get:()=>value,set:next=>{value=cleanConfig(next)}});
   }catch{}
   return player;
 }
 if(!Object.getOwnPropertyDescriptor(window,'ytplayer')){
   let player;
   Object.defineProperty(window,'ytplayer',{configurable:true,enumerable:true,get:()=>player,set:next=>{player=hookPlayer(next)}});
 }else hookPlayer(window.ytplayer);

 const css='ytd-ad-slot-renderer,ytd-display-ad-renderer,ytd-in-feed-ad-layout-renderer,ytd-promoted-sparkles-web-renderer,ytd-action-companion-ad-renderer,ytd-companion-slot-renderer,ytd-promoted-video-renderer,ytd-player-legacy-desktop-watch-ads-renderer,ytd-banner-promo-renderer,#player-ads,#masthead-ad,.ytp-ad-overlay-container,.ytp-ad-image-overlay,.ytp-ad-text-overlay,.ytp-ad-player-overlay-flyout-cta{display:none!important}';
 let pending=false,last=-Infinity,lastPost=-Infinity;
 function shown(el){
   if(!el||el.disabled||el.getAttribute('aria-disabled')==='true')return false;
   const box=el.getBoundingClientRect();
   if(!(box.width>0&&box.height>0))return false;
   const style=getComputedStyle(el);
   return style.visibility==='visible'&&style.display!=='none'&&style.opacity!=='0';
 }
 function visible(root,selector){
   return Array.from(root.querySelectorAll(selector)).find(shown);
 }
 // Skip buttons are only looked for inside an active ad. Normal playback controls are never candidates.
 const AD_ACTIVE='.ad-showing,.ad-interrupting';
 const AD_PARTS='.ytp-ad-player-overlay,.ytp-ad-player-overlay-layout,.ytp-ad-module,.ytp-ad-text,.ytp-ad-badge,.ytp-ad-skip-button-container,.ytp-skip-ad';
 const SKIP='button.ytp-skip-ad-button,button.ytp-ad-skip-button,button.ytp-ad-skip-button-modern,.ytp-ad-skip-button-container button,button.ytp-ad-skip-button-slot,.ytp-skip-ad button,.ytp-skip-ad-button,.ytp-ad-skip-button,.ytp-ad-skip-button-modern,button[aria-label^="Skip" i]';
 const CONTROLS='.ytp-next-button,.ytp-prev-button,.ytp-play-button,.ytp-chrome-bottom,.ytp-chrome-controls,.ytp-right-controls,.ytp-left-controls';
 function findSkip(player){
   const roots=player.matches(AD_ACTIVE)?[player]:Array.from(player.querySelectorAll(AD_PARTS)).filter(shown);
   for(const root of roots){
     const button=Array.from(root.querySelectorAll(SKIP)).find(el=>shown(el)&&!el.closest(CONTROLS));
     if(button)return button;
   }
   return null;
 }
 // YouTube ignores script-made clicks on some skip buttons, so ask the host for a real one at the same spot.
 function requestTrustedClick(){
   const player=document.querySelector('#movie_player'),button=player&&findSkip(player);
   if(!button||performance.now()-lastPost<500)return;
   const box=button.getBoundingClientRect(),x=box.left+box.width/2,y=box.top+box.height/2;
   if(!Number.isFinite(x)||!Number.isFinite(y)||x<0||y<0||x>innerWidth||y>innerHeight)return;
   // Never click through something that covers the button.
   const top=document.elementFromPoint(x,y);
   if(!top||!button.contains(top))return;
   lastPost=performance.now();
   try{window.chrome.webview.postMessage({type:'px-yt-skip',x,y})}catch{}
 }
 function check(){
   pending=false;
   const player=document.querySelector('#movie_player');
   if(!player || performance.now()-last<300)return;
   const skip=findSkip(player);
   if(skip){
     last=performance.now();skip.click();setTimeout(requestTrustedClick,150);return;
   }
   if(!player.matches(AD_ACTIVE))return;
   // Seek only a short, separate ad clip with visible ad controls. Never seek a live stream.
   const video=player.querySelector('video.html5-main-video');
   const badge=visible(player,'.ytp-ad-preview-container,.ytp-ad-text,.ytp-ad-simple-ad-badge,.ytp-ad-duration-remaining,.ytp-ad-badge,.ytp-ad-preview-text,.ytp-ad-player-overlay-instream-info,.ytp-ad-button-link,.ytp-ad-visit-advertiser-button,.ytp-ad-skip-button-countdown');
   if(!video||!badge||
      !player.classList.contains('ad-showing')||player.classList.contains('ytp-live')||
      video.paused||video.seeking||video.readyState<2||!(video.duration>0&&video.duration<=180)||
      video.currentTime>=video.duration-.15||!video.seekable.length)return;
   if(video.seekable.end(video.seekable.length-1)>=video.duration-.1){
     last=performance.now();
     try{video.currentTime=video.duration-.05}catch{}
   }
 }
 function queue(){
   if(!pending){pending=true;setTimeout(check,100)}
 }
 function start(){
   const style=document.createElement('style');style.textContent=css;
   (document.head||document.documentElement).append(style);
   new MutationObserver(queue).observe(document.documentElement,{subtree:true,childList:true,attributes:true,attributeFilter:['class','disabled','hidden','aria-disabled']});
   document.addEventListener('yt-navigate-finish',queue);
   for(const event of ['timeupdate','playing','loadedmetadata','durationchange','canplay'])document.addEventListener(event,queue,true);
   queue();
 }
 if(document.documentElement)start();else document.addEventListener('DOMContentLoaded',start,{once:true});
})();
