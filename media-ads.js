(()=>{
 'use strict';
 // Media and social ad layer. Runs beside youtube.js, only in the top document of an HTTPS page on a
 // supported host, and only while AdBlock is active for that host (the host leaves it out otherwise).
 if(window!==top||location.protocol!=='https:')return;
 const host=location.hostname.toLowerCase();
 if(MEDIA_EXCLUDED_HOSTS.includes(host))return;
 const on=domain=>host===domain||host.endsWith('.'+domain);
 // YouTube and YouTube Music are handled by youtube.js.
 if(on('youtube.com'))return;

 // ---- Site table -------------------------------------------------------------------------------
 // media: player sites that get banner hiding, ad-only skip clicks and ad-break mute/seek.
 // social: feed sites that get sponsored-card hiding only.
 // css: extra rules to hide. active: selectors that mean an ad break is playing right now.
 // card/label: a feed card is hidden when one of its label elements reads exactly like an ad label.
 const SITES=[
  {id:'spotify',kind:'media',hosts:['spotify.com'],
   css:'[data-testid="embedded-ad"],[data-testid="ad-slot"],[data-testid="home-ad-card"],[data-testid="leavebehind-advertiser"],[data-testid="sponsored-playlist"],[data-testid="upgrade-button"],[data-testid="upsell-banner"],a[href*="/premium"][data-testid*="upsell" i]',
   active:'[data-testid="context-item-info-ad-subtitle"],[data-testid="ad-type-label"],[data-testid="now-playing-widget"][aria-label*="Advertisement" i],[data-testid="now-playing-widget"] a[href*="/ad/"]'},
  {id:'soundcloud',kind:'media',hosts:['soundcloud.com'],
   css:'.sidebarModule.promoted,.soundList__item:has(.sc-promoted),.soundList__item:has(.promotedBadge),.promotedBadge,.l-ads,.adUpsell,.upsellBanner,.header__upsellWrapper,.playbackSoundBadge__adLink',
   active:'.playControls.is-ad,.playbackSoundBadge.is-ad,.playControls__ad,.playControls .adIndicator'},
  {id:'pandora',kind:'media',hosts:['pandora.com'],
   css:'.DisplayAdController,[data-qa="banner_ad"],[data-qa="display_ad"],.AdSlot,.adSlot,[data-qa="upsell_banner"]',
   active:'[data-qa="ad_label"],[data-qa="audio_ad"],.Tuner__Audio__Ad,.VideoAdUI'},
  {id:'iheart',kind:'media',hosts:['iheart.com'],css:'[data-test="ad-container"],[data-test*="display-ad" i],.ad-slot,[class*="AdSlot"]',active:'[data-test="ad-playing"],[data-test="preroll-ad"]'},
  {id:'tunein',kind:'media',hosts:['tunein.com'],css:'[data-testid*="display-ad" i],[class*="displayAd"],[id^="adhesion"],[data-testid="upsellBanner"]',active:'[data-testid*="preroll" i],[class*="preroll" i]'},
  {id:'deezer',kind:'media',hosts:['deezer.com'],css:'[data-testid="ad-banner"],.ads-container,#page_sidebar .advertising',active:'[data-testid="audio-ad"],.player-ad'},
  {id:'amazonmusic',kind:'media',hosts:['music.amazon.com'],css:'[data-testid*="ad-banner" i]',active:'[data-testid*="audio-ad" i]'},
  {id:'tidal',kind:'media',hosts:['tidal.com'],css:'',active:''},
  {id:'bandcamp',kind:'media',hosts:['bandcamp.com'],css:'',active:''},
  {id:'netflix',kind:'media',hosts:['netflix.com'],css:'',active:'[data-uia="ads-info-container"],[data-uia*="ad-break" i],[data-uia="ads-info-text"]'},
  {id:'primevideo',kind:'media',hosts:['primevideo.com'],css:'[class*="atvwebplayersdk-ad-banner"]',
   active:'[class*="atvwebplayersdk-ad-timer"],[class*="atvwebplayersdk-adtimeindicator"],[class*="atvwebplayersdk-ad-text"]'},
  {id:'disneyplus',kind:'media',hosts:['disneyplus.com'],css:'',active:'[class*="ad-badge"],[data-testid*="ad-countdown" i],[data-testid*="ad-break" i]'},
  {id:'hulu',kind:'media',hosts:['hulu.com'],css:'.AdBanner,.ad-banner,[class*="PauseAd"],[data-testid="pause-ad"]',active:'.AdUnitView,[class*="AdBadge"],[data-automationid*="ad-countdown" i]'},
  {id:'max',kind:'media',hosts:['max.com','hbomax.com'],css:'[data-testid="pause-ad"]',active:'[data-testid*="ad-countdown" i],[data-testid*="ad-break" i],[class*="AdBreak"]'},
  {id:'paramount',kind:'media',hosts:['paramountplus.com'],css:'.pause-ad,[class*="pause-ad"]',active:'.ad-ui,[class*="aa-ad-"],[class*="ad-countdown"]'},
  {id:'peacock',kind:'media',hosts:['peacocktv.com'],css:'[class*="pause-ad"]',active:'.ad-countdown__container,[class*="ad-countdown"]'},
  {id:'crunchyroll',kind:'media',hosts:['crunchyroll.com'],css:'.erc-ad-banner,[class*="ad-banner"],[class*="AdBanner"],.app-promo-banner',active:'[class*="ad-countdown"]'},
  {id:'plex',kind:'media',hosts:['plex.tv'],css:'[class*="AdBanner"],[data-testid*="display-ad" i]',active:'[class*="AdOverlay"],[data-testid*="ad-countdown" i]'},
  {id:'vimeo',kind:'media',hosts:['vimeo.com'],css:'',active:''},
  {id:'rumble',kind:'media',hosts:['rumble.com'],css:'.media-page-related-media-desktop-sidebar-ads,[class*="video-ad-"],[id^="rumble-ad"],.rumble-ad,.ad-container-wrapper',active:'[class*="ad-indicator"],.video-ad-indicator'},
  {id:'twitch',kind:'media',hosts:['twitch.tv'],css:'[data-test-selector="ad-banner-default-text"],[data-a-target="video-ad-banner"],.stream-display-ad__wrapper,[data-test-selector="sda-wrapper"]',
   active:'[data-a-target="video-ad-label"],[data-a-target="video-ad-countdown"]'},
  {id:'kick',kind:'media',hosts:['kick.com'],css:'[id^="kick-ad"],[class*="kick-ad"]',active:''},
  {id:'apple',kind:'media',hosts:['music.apple.com','tv.apple.com','podcasts.apple.com'],css:'',active:''},
  {id:'reddit',kind:'social',hosts:['reddit.com'],
   css:'shreddit-ad-post,shreddit-comments-page-ad,shreddit-sidebar-ad,shreddit-dynamic-ad-link,faceplate-tracker[noun="ad_post"],.promotedlink,[data-promoted="true"],[data-testid="ad-post"],article:has(> shreddit-ad-post)',
   card:'shreddit-post,article,div.thing',label:'[slot="credit-bar"] span,.promoted-tag,span.promoted-label'},
  {id:'x',kind:'social',hosts:['x.com','twitter.com'],
   css:'[data-testid="cellInnerDiv"]:has([data-testid="promotedIndicator"]),[data-testid="cellInnerDiv"]:has(article [data-testid="placementTracking"] [data-testid="promotedIndicator"])',
   card:'[data-testid="cellInnerDiv"]',label:'article[data-testid="tweet"] [data-testid="User-Name"] ~ div span,article[data-testid="tweet"] div[dir="ltr"] > span'},
  {id:'facebook',kind:'social',hosts:['facebook.com'],
   css:'[data-pagelet^="FeedUnit"]:has(a[href*="/ads/about"]),[data-pagelet^="FeedUnit"]:has(a[aria-label="Sponsored"])',
   card:'[data-pagelet^="FeedUnit"],div[role="article"],[data-pagelet="RightRail"] > div > div',label:'a[aria-label="Sponsored"],h4 + div a span,span > a > span,h3 span'},
  {id:'instagram',kind:'social',hosts:['instagram.com'],css:'article:has(a[href*="/ads/"])',card:'article',label:'header span,header div > span'},
  {id:'threads',kind:'social',hosts:['threads.com','threads.net'],css:'',card:'div[data-pressable-container="true"]',label:'span'},
  {id:'linkedin',kind:'social',hosts:['linkedin.com'],
   css:'.feed-shared-update-v2:has(.update-components-actor__sub-description a[href*="/ads/"]),.ad-banner-container,.ads-container,[data-ad-banner]',
   card:'.feed-shared-update-v2,[data-id^="urn:li:activity"],[data-urn^="urn:li:activity"],.occludable-update',label:'.update-components-actor__sub-description span[aria-hidden="true"],.update-components-actor__description span[aria-hidden="true"],.feed-shared-actor__sub-description span'},
  {id:'tiktok',kind:'social',hosts:['tiktok.com'],css:'[data-e2e="recommend-list-item-container"]:has([data-e2e*="ad-tag" i]),[data-e2e*="ad-tag" i]',card:'[data-e2e="recommend-list-item-container"],article',label:'[data-e2e*="ad" i],span'},
  {id:'pinterest',kind:'social',hosts:['pinterest.com'],css:'[data-test-id="pin"]:has([data-test-id="oneTapPromotedPin"]),[data-test-id="pinWrapper"]:has([data-test-id="oneTapPromotedPin"]),[data-test-id="pin"]:has([title="Promoted"])',card:'[data-test-id="pin"],[data-grid-item="true"]',label:'[data-test-id*="promoted" i],span,div'},
  {id:'tumblr',kind:'social',hosts:['tumblr.com'],css:'[data-testid="advertisement"],[data-id="ad"],article:has([data-testid="sponsored-label"]),[aria-label="Advertisement"]',card:'article,[data-cell-id]',label:'[data-testid="sponsored-label"],header span'},
  {id:'snapchat',kind:'social',hosts:['snapchat.com'],css:'',card:'',label:''},
  {id:'bluesky',kind:'social',hosts:['bsky.app'],css:'',card:'',label:''},
  {id:'mastodon',kind:'social',hosts:['mastodon.social'],css:'',card:'',label:''},
  {id:'messaging',kind:'social',hosts:['messenger.com','web.whatsapp.com','web.telegram.org','discord.com','app.slack.com','teams.microsoft.com'],css:'',card:'',label:''}
 ];
 const site=SITES.find(s=>s.hosts.some(on));
 if(!site)return;

 const GENERIC_CSS='ins.adsbygoogle,iframe[id^="google_ads_iframe"],div[id^="google_ads_iframe"],iframe[src*="doubleclick.net"],iframe[src*="amazon-adsystem.com"],iframe[src*="fwmrm.net"],[data-google-query-id]';
 // Words that never belong to an ad skip control, so Skip Intro, Skip Recap, Next Episode and track skips stay untouched.
 const NEVER=/intro|recap|credit|opening|outro|theme|next|previous|prev\b|episode|preview|summary|song|track|chapter|season|forward|backward|rewind|\bback\b|seconds?\b|\d+\s*s\b|\d/i;
 const SKIP_LABEL=/^\s*skip(\s+(this\s+)?(ad|ads|advert|advertisement|commercial)s?)?\s*[›»>→▶⏭]*\s*$/i;
 // An ad break is playing. Tokens are matched on word boundaries, so classes like "head-break" never count.
 const BREAK=/(?:^|[-_\s])(?:ads?|advert|advertisement|commercial)[-_]?(?:break|pod|showing|playing|interrupting|countdown|timer|remaining|progress|skip)(?=$|[-_\s])|(?:^|[a-z0-9])(?:Ads?|Advert)(?:Break|Pod|Showing|Playing|Interrupting|Countdown|Timer|Remaining|Progress|Skip)(?=$|[A-Z_-])/;
 // An ad container or overlay. Skip buttons are only searched inside these (or inside BREAK elements).
 const CONTAINER=/(?:^|[-_\s])(?:ads?|advert|advertisement|commercial)[-_]?(?:overlay|container|ui|controls|indicator|player|module|unit|marker|info|label|badge|slate|layer)(?=$|[-_\s])|(?:^|[a-z0-9])(?:Ads?|Advert)(?:Overlay|Container|UI|Ui|Controls|Indicator|Player|Module|Unit|Marker|Info|Label|Badge|Slate|Layer|View)(?=$|[A-Z_-])/;
 const AD_TEXT=/^(?:ad|ads|advertisement|commercial)(?:\s*\(?\s*\d+\s*(?:of|\/)\s*\d+\s*\)?)?(?:\s*[·•|:\-–]?\s*\d{1,2}:\d{2})?$/i;
 const SOCIAL_LABEL=/^(?:sponsored|promoted|ad|promoted by .{1,60}|paid partnership)$/i;
 const ATTRS=['class','id','data-testid','data-uia','data-a-target','data-automationid','data-automation-id','data-qa','data-test','data-e2e','data-test-selector'];
 const CANDIDATES=ATTRS.map(a=>'['+a+'*="ad" i]').join(',');

 function shown(el){
  if(!el||!el.isConnected)return false;
  const box=el.getBoundingClientRect();
  if(!(box.width>0&&box.height>0))return false;
  const style=getComputedStyle(el);
  return style.visibility!=='hidden'&&style.display!=='none'&&style.opacity!=='0';
 }
 function tokens(el){
  const out=[];
  for(const a of ATTRS){
   const v=a==='class'?(typeof el.className==='string'?el.className:el.getAttribute('class')):el.getAttribute(a);
   if(v)out.push(...String(v).split(/\s+/).filter(Boolean));
  }
  return out;
 }
 const matches=(el,re)=>tokens(el).some(t=>re.test(t));

 function addStyle(text){
  if(!text)return;
  const style=document.createElement('style');
  style.textContent=text+'{display:none!important}';
  (document.head||document.documentElement).append(style);
 }

 // ---- Media: ad-only skip, mute and seek -----------------------------------------------------------
 const tracked=new Set();
 if(site.kind==='media'){
  // Players that never attach their media element to the page (audio ads) are still seen when they play.
  const play=HTMLMediaElement.prototype.play;
  HTMLMediaElement.prototype.play=function(){
   try{tracked.add(this);if(tracked.size>24)tracked.delete(tracked.values().next().value)}catch{}
   return play.apply(this,arguments);
  };
 }
 function adElements(){
  const breaks=[],containers=[];
  let list=[];
  try{list=Array.from(document.querySelectorAll(CANDIDATES)).slice(0,1500)}catch{}
  if(site.active)try{for(const el of document.querySelectorAll(site.active))breaks.push(el)}catch{}
  for(const el of list){
   if(matches(el,BREAK))breaks.push(el);
   else if(matches(el,CONTAINER))containers.push(el);
  }
  return {breaks:breaks.filter(shown),containers:containers.filter(shown)};
 }
 function playing(){
  const all=new Set([...document.querySelectorAll('video,audio'),...tracked]);
  return [...all].filter(m=>m&&!m.paused&&!m.ended);
 }
 // Stitched breaks often show only a short label such as "Ad 1 of 2 · 0:30" over the player.
 function textBreak(media){
  for(const m of media){
   let root=m.parentElement;
   for(let i=0;i<4&&root&&root!==document.body;i++)root=root.parentElement;
   if(!root)continue;
   let n=0;
   for(const el of root.querySelectorAll('span,div,p,b,strong,label')){
    if(++n>400)break;
    if(el.childElementCount)continue;
    const text=(el.textContent||'').trim();
    if(text.length&&text.length<=24&&AD_TEXT.test(text)&&shown(el))return el;
   }
  }
  return null;
 }
 function skipButton(roots){
  for(const root of roots){
   const list=root.matches('button,[role="button"]')?[root]:Array.from(root.querySelectorAll('button,[role="button"]'));
   for(const el of list){
    if(el.disabled||el.getAttribute('aria-disabled')==='true'||!shown(el))continue;
    const labels=[el.textContent,el.getAttribute('aria-label'),el.getAttribute('title')].map(x=>(x||'').replace(/\s+/g,' ').trim()).filter(Boolean);
    if(!labels.length||labels.some(x=>x.length>40||NEVER.test(x))||!labels.some(x=>SKIP_LABEL.test(x)))continue;
    return el;
   }
  }
  return null;
 }
 let lastClick=-Infinity,lastPost=-Infinity;
 function requestTrustedClick(button){
  if(!button||!button.isConnected||performance.now()-lastPost<500)return;
  const box=button.getBoundingClientRect(),x=box.left+box.width/2,y=box.top+box.height/2;
  if(!Number.isFinite(x)||!Number.isFinite(y)||x<0||y<0||x>innerWidth||y>innerHeight)return;
  const topEl=document.elementFromPoint(x,y);
  if(!topEl||!button.contains(topEl))return;
  lastPost=performance.now();
  try{window.chrome.webview.postMessage({type:'px-ad-skip',x,y})}catch{}
 }
 // Volume state the user had before an ad break, restored when the break ends. Never left muted by us.
 const saved=new Map();
 function muteForAd(m){
  if(saved.has(m))return;
  saved.set(m,{muted:m.muted,ours:!m.muted,user:false});
  if(!m.muted){
   m.muted=true;
   m.addEventListener('volumechange',function watch(){
    const s=saved.get(m);
    if(!s){m.removeEventListener('volumechange',watch);return}
    if(!m.muted)s.user=true;
   });
  }
 }
 function restore(keep){
  for(const [m,s] of saved){
   if(keep.has(m))continue;
   saved.delete(m);
   try{if(s.ours&&!s.user&&m.muted)m.muted=s.muted}catch{}
  }
 }
 function separateClip(m,containers){
  return matches(m,CONTAINER)||containers.some(c=>c.contains(m));
 }
 function seekable(m){
  try{
   return !m.mediaKeys&&!m.seeking&&m.readyState>=2&&Number.isFinite(m.duration)&&m.duration>0&&m.duration<=180&&
    m.currentTime<m.duration-.15&&m.seekable&&m.seekable.length&&m.seekable.end(m.seekable.length-1)>=m.duration-.1;
  }catch{return false}
 }
 function checkMedia(){
  const {breaks,containers}=adElements();
  const button=skipButton([...breaks,...containers]);
  if(button&&performance.now()-lastClick>=300){
   lastClick=performance.now();
   try{button.click()}catch{}
   setTimeout(()=>requestTrustedClick(button),150);
  }
  const media=playing();
  const active=breaks.length>0||(media.length>0&&!!textBreak(media));
  const keep=new Set();
  if(active){
   for(const m of media){
    keep.add(m);muteForAd(m);
    // Only a separate, non-DRM, short, seekable clip is fast-forwarded. Live streams have no finite duration.
    // Player roots carry break-state classes (ad-showing), so only ad containers and overlays mark a separate clip.
    if(separateClip(m,containers)&&seekable(m)){try{m.currentTime=m.duration-.05}catch{}}
   }
   // Media that paused mid-break stays muted until the break ends.
   for(const m of saved.keys())keep.add(m);
  }
  restore(keep);
 }

 // ---- Social: sponsored feed cards -------------------------------------------------------------------
 function checkSocial(){
  if(!site.card||!site.label)return;
  let n=0;
  for(const label of document.querySelectorAll(site.label)){
   if(++n>3000)break;
   const text=(label.textContent||'').replace(/\s+/g,' ').trim();
   if(!text||text.length>80||!SOCIAL_LABEL.test(text))continue;
   // Labels inside the post's own text are ordinary words, not ad markers.
   if(label.closest('[data-testid="tweetText"],[data-testid="postText"],.feed-shared-update-v2__description,.update-components-text,[slot="text-body"],[data-ad-preview="message"],[data-e2e="video-desc"],[data-e2e="browse-video-desc"],h1,h2,p'))continue;
   const card=label.closest(site.card);
   if(card&&card!==document.body&&card!==document.documentElement&&card.style.display!=='none')card.style.setProperty('display','none','important');
  }
 }

 let pending=false,last=0;
 function check(){
  pending=false;last=performance.now();
  try{site.kind==='media'?checkMedia():checkSocial()}catch{}
 }
 function queue(){
  if(pending)return;
  pending=true;
  setTimeout(check,Math.max(60,250-(performance.now()-last)));
 }
 function start(){
  addStyle([GENERIC_CSS,site.css].filter(Boolean).join(','));
  new MutationObserver(queue).observe(document.documentElement,{subtree:true,childList:true,attributes:true,attributeFilter:['class','hidden','disabled','aria-disabled','aria-label','data-testid','style']});
  if(site.kind==='media'){
   for(const event of ['playing','play','timeupdate','loadedmetadata','durationchange','ended','pause'])document.addEventListener(event,queue,true);
   // Restores the user's volume even when a break ends without any page change.
   setInterval(()=>{if(saved.size)queue()},1000);
  }
  queue();
 }
 if(document.documentElement)start();else document.addEventListener('DOMContentLoaded',start,{once:true});
})();
