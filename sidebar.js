// Offline marks are keyed by site, never by the user-editable app name.
const sidebarImages=new Map(), requestedIcons=new Set();
const marks=(()=>{
 const circle=(c,r=11)=>'<circle cx="12" cy="12" r="'+r+'" fill="'+c+'"/>';
 const path=(d,c='white')=>'<path fill="'+c+'" d="'+d+'"/>';
 const line=(d,c='white',w=2)=>'<path stroke="'+c+'" stroke-width="'+w+'" fill="none" d="'+d+'"/>';
 const box=c=>'<rect x="1" y="1" width="22" height="22" rx="5" fill="'+c+'"/>';
 const play=path('M10 7.8 17 12 10 16.2Z');
 const art=Object.create(null);
 Object.assign(art,{
 'open.spotify.com':circle('#1ed760')+line('M5 9Q12 6 19 10M6 12.5Q12 10 18 13.5M7 16Q12 14 17 16.8','#101412',1.9),
 'music.youtube.com':circle('#ff0033')+line('M19 12a7 7 0 1 1-14 0 7 7 0 1 1 14 0','white',1)+play,
 'soundcloud.com':line('M1 14v2M3 12v5M5 10v8M7 11v7M9 8v10','#ff6200',1.5)+path('M10.5 18.7V6.4A7 7 0 0 1 20 11a4 4 0 1 1 0 7.7Z','#ff6200'),
 'pandora.com':path('M4 2h9c11 0 11 15 0 15h-2v5H4Z','#388bff')+path('M4 2h9q5 0 7 4H4Z','#39caff')+path('M4 13h16q-2 4-8 4h-1v5H4Z','#5055ee'),
 'paramountplus.com':circle('#1268ed')+path('M2 16.5 7 13l5-6 4 5 6 5-8-2-2-5-3 6 2-2-1 4-7 1Z')+Array.from({length:11},(_,i)=>'<circle cx="12" cy="3.4" r=".81" transform="rotate('+((i-5)*18)+' 12 12)" fill="white"/>').join('')+line('M17 17v4m-2-2h4','white',1.3),
 'plex.tv':path('M5 1h7l7 11-7 11H5l7-11Z','#e5a00d'),
 'rumble.com':path('M3 5Q3 0 9 2L21 9Q25 12 21 15L9 22Q3 24 3 19Z','#85c742')+path('M8 7Q8 6 10 7L17 11Q19 12 17 13L10 17Q8 18 8 17Z','#101412'),
 'youtube.com':'<rect x=".5" y="4" width="23" height="16" rx="5" fill="#ff0033"/>'+play,
 'netflix.com':path('M5 2h5v20l-5 1Zm9 0h5v21l-5-1Z','#b20710')+path('M5 2h5l9 21-5-1Z','#ff1522'),
 'music.apple.com':box('#fb3756')+path('M9 7l10-2v11a3 3 0 1 1-2-3V9l-6 1v8a3 3 0 1 1-2-3Z'),
 'bandcamp.com':path('M1 18 8 6h15l-7 12Z','#45a5bd'),
 'tidal.com':path('M0 8l4-4 4 4-4 4Zm8 0 4-4 4 4-4 4Zm8 0 4-4 4 4-4 4Zm-8 8 4-4 4 4-4 4Z'),
 'primevideo.com':box('#087acd')+path('M9 5 17 10 9 15Z')+line('M5 17q7 5 14 0m-3-.5 3.5-.2-.5 3','white',1.4),
 'crunchyroll.com':circle('#ff640a')+circle('#111',8)+ '<circle fill="#ff640a" cx="14" cy="14" r="7"/><circle fill="#111" cx="17" cy="10" r="3"/>',
 'facebook.com':circle('#1877f2')+path('M10 23V14H7v-4h3V8q0-6 7-5v4q-3-.5-3 2v1h3l-.5 4H14v9Z'),
 'instagram.com':box('#e33683')+line('M9 5h6q4 0 4 4v6q0 4-4 4H9q-4 0-4-4V9q0-4 4-4ZM15 12a3 3 0 1 1-6 0 3 3 0 1 1 6 0M16.5 7.5h.01','white',1.6),
 'x.com':line('M3 3h5l13 18h-5ZM3 21l7.5-8M14 10l7-7','white',1.6),
 'twitch.tv':path('M3 1h20v14l-6 6h-5l-4 3v-3H2V5Z','#9146ff')+path('M6 3h15v11l-4 4h-5l-3 3v-3H6Z')+line('M12 7v5m5-5v5','#9146ff'),
 'web.telegram.org':circle('#28a8ea')+path('M4 12 20 5l-3 14-6-4 6-7-8 6Z'),
 'coinbase.com':circle('#1652f0')+circle('white',7)+ '<rect x="9" y="9" width="6" height="6" fill="#1652f0"/>',
 'binance.com':path('M12 1l7 7-3 3-4-4-4 4-3-3Zm0 22-7-7 3-3 4 4 4-4 3 3ZM1 12l3-3 3 3-3 3Zm8 0 3-3 3 3-3 3Zm8 0 3-3 3 3-3 3Z','#f3ba2f'),
 'claude.ai':Array.from({length:12},(_,i)=>'<path stroke="#e18259" stroke-width="2.5" d="M12 12V'+(i%3+2)+'" transform="rotate('+(i*30)+' 12 12)"/>').join(''),
 'gemini.google.com':path('M12 0Q13 11 24 12 13 13 12 24 11 13 0 12 11 11 12 0','#78a6ff'),
 });
 const dot=(x,y,r,c='white')=>'<circle cx="'+x+'" cy="'+y+'" r="'+r+'" fill="'+c+'"/>';
 const ring=(x,y,r,c,w=2)=>'<circle cx="'+x+'" cy="'+y+'" r="'+r+'" fill="none" stroke="'+c+'" stroke-width="'+w+'"/>';
 const rotate=(count,shape)=>Array.from({length:count},(_,i)=>'<g transform="rotate('+i*360/count+' 12 12)">'+shape+'</g>').join('');
 const word=(s,c,size,width=20,y=12)=>'<text x="12" y="'+y+'" text-anchor="middle" dominant-baseline="central" fill="'+c+'" font-size="'+size+'" font-weight="900" font-family="Arial" textLength="'+width+'" lengthAdjust="spacingAndGlyphs">'+s+'</text>';
 const apple=path('M13 7q-1-4 4-6 0 5-4 6M19 9q-5 5 1 9-3 7-6 4-2-1-4 0-4 2-7-7-2-10 8-7 5-2 8 1');
 const xbox=circle('#107c10')+path('M4 5q3-4 8 0 5-4 8 0-3-2-6 3 8 9 6 11-1-4-8-9-7 5-8 9-2-2 6-11Q7 3 4 5');
 const phone=path('M6 8q1-3 3-2l2 4-2 1q1 3 5 4l1-2 4 2q0 5-6 3Q6 15 6 8');
 const music=path('M10 11v4a2.4 2.4 0 1 1-2-2V8l9-2v8a2.4 2.4 0 1 1-2-2V9Z');
 const note='M14 3v13a4.6 4.6 0 1 1-5-4.5M14 3q.5 5 6 6';
 Object.assign(art,{
 // Media
 'music.amazon.com':box('#5123ba')+music+line('M4 18q8 6 16-1m-3 0h3v3','#42f7f0',1.5),
 'deezer.com':[6,11,15,17,13,10,13,17,15,11,6].map((h,i)=>line('M'+(2+2*i)+' '+(12-h/2)+'v'+h,'#b163ff',1.6)).join(''),
 'iheart.com':path('M12 22 2 12C-3 4 7-2 12 5c5-7 15-1 10 7Z','#ed1640')+dot(12,10,2)+line('M12 16v5m-4-8q-3-3 0-6m8 6q3-3 0-6','white',1.4),
 'tunein.com':box('#22f6b6')+line('M4 9h8v8H4ZM12 6h8v11h-8ZM6 12h4m-2 0v3m7-5v4m2-4v4','#102530',1.45),
 'podcasts.apple.com':box('#b143db')+ring(12,11,8,'white',1.45)+ring(12,11,5,'white',1.25)+dot(12,10,2)+line('M12 15v5','#b143db',7)+path('M9.5 15q2.5-3 5 0L14 21q-2 2-4 0Z'),
 'disneyplus.com':box('#004e66')+line('M4 8Q8 3 18 6m0 0h4m-2-2v4','#69ebef',1.2)+line('M5 10c16-4 20 12 1 7q-2-2 5-3M8 12v8','white',1.65),
 'hulu.com':box('#121e19')+word('hulu','#1ce783',11,21),
 'hbomax.com':box('#030303')+word('HBO','white',8,17,8)+word('max','white',9,19,16),
 'tv.apple.com':box('#060606')+'<g transform="translate(1 5) scale(.57)">'+apple+'</g>'+path('M13 9h4v1.5h-4zM14 7h1.5v8h1.7v1.5H14zM17 9h1.6l1.4 5 1.4-5H23l-2.3 7.5h-1.4Z'),
 'peacocktv.com':box('#080808')+line('M6 21V8m0 5a5 5 0 1 1 10 0 5 5 0 0 1-10 0','white',2.5)+['#fece00','#ff7200','#ef354c','#974bd4','#2196ef','#26cb72'].map((c,i)=>dot(19.6,4.5+i*3,1.25,c)).join(''),
 'vimeo.com':path('M1 8q7-9 9-2l2 10q4-4 4-7 0-2-3-1 4-9 10-4 1 7-11 17-4 4-6-9Q5 6 2 10Z','#1ab7ea'),
 // Social media
 'messenger.com':circle('#7056ff')+path('M3 15v8l7-4Z','#7056ff')+path('M4 16 10 8l5 3 5-3-6 8-5-3Z'),
 'threads.com':box('#050505')+line('M18 8C16 1 4 1 4 12s13 11 15 5c3-8-12-8-10-2 2 4 8 1 6-5q-2-4-6-1','white',1.95),
 'tiktok.com':line(note,'#26f1e9',4)+'<g transform="translate(1.6 1.1)">'+line(note,'#fe2c55',4)+'</g>'+line(note,'white',2.8),
 'web.snapchat.com':box('#fffc00')+'<path stroke="black" stroke-width="1.15" fill="white" d="M7 11C5 1 19 1 17 11l2-1q2 1-1 3 0 2 3 3l-3 2-3 .5q-3 3-6 0L6 18l-3-2q3-1 3-3-3-2-1-3Z"/>',
 'reddit.com':circle('#ff4500')+line('M12 10l2-6 4 1','white',1.3)+dot(18,5,1.6)+dot(5,12,2)+dot(19,12,2)+'<ellipse cx="12" cy="14" rx="8" ry="5.5" fill="white"/>'+dot(9,13,1.4,'#ff4500')+dot(15,13,1.4,'#ff4500')+line('M9 16q3 2 6 0','#ff4500',1.1),
 'linkedin.com':box('#0a75b8')+dot(6,6,1.9)+path('M4.4 9h3.2v11H4.4ZM10 9h3v1.5q7-5 7 3V20h-3v-6q0-4-4-1v7h-3Z'),
 'pinterest.com':circle('#e60023')+path('M7 22l2-9Q8 6 13 9l-1 6c5 4 8-10 0-9-5 0-6 5-4 8l-1 2C0 11 7 1 15 4c10 3 4 18-4 13l-2 6Z'),
 'bsky.app':path('M12 11C5-1-1 0 2 11q1 2 5 2c-10-1 2 17 5 3 3 14 15-4 5-3q4 0 5-2c3-11-3-12-10 0','#168bfe'),
 'mastodon.social':path('M3 19Q0 4 5 3q7-3 14 0 5 1 2 12-2 4-14 2 0 4 9 2v3q-10 3-13-3','#7771fa')+line('M7 14V8q3-4 5 1v4-4q2-5 5-1v6','white',2.4),
 'tumblr.com':box('#35465c')+path('M10 3h4v5h4v3h-4v5q0 3 4 1v4q-8 2-8-5v-5H7V8q3-1 3-5'),
 'web.whatsapp.com':path('M2 22l2-7 6 5Z','#25d366')+circle('#25d366',10)+ring(12,12,10,'white',1.3)+phone,
 'discord.com':box('#5865f2')+path('M3 16Q3 9 7 6l3-1 1 2h2l1-2 3 1q4 3 4 10l-4 3-2-2q-3 1-6 0l-2 2Z')+dot(9,12.5,1.8,'#5865f2')+dot(15,12.5,1.8,'#5865f2'),
 'app.slack.com':['#36c5f0','#2eb67d','#ecb22e','#e01e5a'].map((c,i)=>'<g transform="rotate('+i*90+' 12 12)">'+line('M3 9H9',c,4.5)+dot(9,3.5,2.2,c)+'</g>').join(''),
 'teams.microsoft.com':dot(14,5,3.5,'#9a9df6')+dot(20,7,2.3,'#736fe8')+path('M16 11h7v6q-3 6-7 0Z','#736fe8')+path('M8 10h11v7q-5 10-11 0Z','#9397f6')+path('M1 7h12v12H1Z','#5458bd')+line('M4 10h6m-3 0v6','white',1.8),
 // AI
 'chatgpt.com':rotate(6,line('M9 13.73V6.5C9 .4 17.4-.2 19 4.5L12 8.54','white',1.65)),
 'copilot.microsoft.com':line('M6 11 8 5Q9 1 13 3l4 4','#35bcff',4)+line('M12 7H6Q4 7 3 12l-1 3q0 4 6 3','#27d68c',4)+line('M17 7q6-2 4 5l-2 5q-1 2-6 1','#ff9a36',4)+line('M9 18l4-11q1-2 4-1M8 18l3 3h4l2-2','#b178ff',4),
 'grok.com':ring(12,12,9,'white',1.8)+path('M1 23 11 9 23 1 13 15Z')+line('M4 14 11 6M14 18l7-8','#101412',2),
 'perplexity.ai':line('M12 1v22M4 8V2l16 14v6L4 8ZM20 8V2L4 16v6L20 8ZM4 17H2V8h20v9h-2','#57d7d2',1.45),
 'chat.deepseek.com':path('M1 10q4 4 8-1 3-3 8 2-2-4 0-6l2 2 4-2q0 6-4 7-1 10-12 7Q1 16 1 10Z','#5289ff')+dot(6,12,1)+path('M8 11q4 7 10 5-7 5-10-5'),
 'meta.ai':line('M2 15C4-2 10 7 15 15c5 9 10-1 4-8C13 0 9 22 4 18Q2 18 2 15','#359aff',3.1),
 'chat.mistral.ai':['#ffd83d','#ffaf2c','#ff8019','#ff5310','#ec3211'].map((c,i)=>path('M2 '+(2+i*4)+'h4v4H2Zm16 0h4v4h-4Z'+['','M6 6h12v4H6Z','M6 10h12v4H6Z','M6 14h4v4H6Zm8 0h4v4h-4Z','M6 18h4v4H6Zm8 0h4v4h-4Z'][i],c)).join(''),
 'poe.com':box('#6456ed')+line('M4 20V8q0-3 4-3h9q4 0 4 5v3q0 4-4 4H9l-5 3','white',1.6)+dot(8,11,1)+dot(12,11,1)+dot(16,11,1),
 'notebooklm.google.com':line('M2 19C4 0 20 0 22 19M5 19Q12-3 19 19M8 19Q12 6 16 19M11 19q1-5 2 0','white',1.65),
 'huggingface.co':circle('#ffce45',9.5)+dot(8,8,1.4,'#493525')+dot(16,8,1.4,'#493525')+path('M8 12q4 2 8 0-4 9-8 0','#493525')+line('M2 14q2 6 7 6l-4-5m17-1q-2 6-7 6l4-5','#ff981e',3),
 'midjourney.com':line('M2 17h20l-4 3H6ZM12 2v15m0-14L3 15l8-1M15 6l6 9-6-1ZM2 22q2-2 4 0t4 0t4 0t4 0t4 0','white',1.45),
 'github.com/copilot':path('M4 5Q12-1 20 5l1 6 2 1v6q-11 9-22 0v-6l2-1Z')+line('M6 7q2-3 5 0v3H6Zm7 0q2-3 5 0v3h-5ZM9 15v2m6-2v2','#20242b',1.8),
 // Crypto and trading
 'robinhood.com':path('M2 22 8 9l6-6 8-2-1 6-9 3 8-1-5 7-6 1 3 1-6 3 3-8Z','#bef42c')+line('M3 22Q11 9 18 5','#101412',1),
 'kraken.com':path('M2 19v-7a10 10 0 0 1 20 0v7a2 2 0 0 1-4 0v-5 5a2 2 0 0 1-4 0v-5 5a2 2 0 0 1-4 0v-5 5a2 2 0 0 1-4 0v-5 5a2 2 0 0 1-4 0','#9366ff')+line('M6 14v6m4-6v6m4-6v6m4-6v6','#101412',.8),
 'binance.us':box('#202731')+'<g transform="translate(2 2) scale(.83)">'+art['binance.com']+'</g>',
 'gemini.com':ring(9,15,7,'#35eafa',2.4)+ring(15,9,7,'#35eafa',2.4)+line('M2 8h14v14','#35eafa',2),
 'crypto.com':path('M12 1 22 6v12l-10 5-10-5V6Z','#214b88')+path('M6 9l2-4h8l2 4Zm0 2 4-1v5l-2 2Zm12 0-4-1v5l2 2Zm-7 4h2l2 3-3 2-3-2Z'),
 'bitstamp.net':box('#00a678')+path('M6 4h5v5q9-3 9 5t-9 6H6ZM11 13v4q5 1 5-2t-5-2','white').replace('<path','<path fill-rule="evenodd"'),
 'okx.com':path('M1 1h7v7H1Zm15 0h7v7h-7ZM8.5 8.5h7v7h-7ZM1 16h7v7H1Zm15 0h7v7h-7Z'),
 'bybit.com':box('#191e27')+word('BYB T','white',8,20)+line('M16 7v6','#ffa900',1.8),
 'bitget.com':line('M3 8h16l-5-5m7 13H5l5 5M19 8l-7 7M5 16l7-7','#14ecf4',3),
 'kucoin.com':line('M3 3v18m0-9 9-9 4 4M3 12l9 9 4-4m0-5 6-6m-6 6 6 6','#25d9a3',2.8)+dot(11,12,2.2,'#25d9a3'),
 'gate.com':ring(12,12,9,'#3375ff',4)+path('M12 1h11v11H12Z','#101412')+path('M12 10h11v4H12Z','#3375ff')+dot(19,5,3,'#26d79c'),
 'mexc.com':path('M0 18 7 6q1-2 3 0l7 12Z','#2fc7ec')+path('M7 18 14 6q1-2 3 0l7 12Z','#2473ff')+path('M7 18l5-8 5 8Z','#174db7'),
 'bitfinex.com':path('M3 19Q0 6 22 2 21 23 5 21L17 7Z','#8abd37')+path('M3 19 17 7 8 18Z','#497d24'),
 'uphold.com':ring(12,12,10,'#52c784',1.6)+line('M3 10Q12 0 21 10M3 14Q12 24 21 14M3 9Q12 20 21 9M12 2V22','#52c784',1.6),
 'etoro.com':box('#75bd25')+path('M6 9Q1 8 4 4q-1 3 5 3h6q6 0 5-3 3 4-2 5v3H6Z')+word('eToro','white',7,20,16),
 'webull.com':circle('#4074ff')+path('M3 8q9 15 18 0-9 22-18 0'),
 'interactivebrokers.com':dot(12,4,3.5,'#ed3844')+path('M1 8h22l-9 5v6l7 4H3l7-4v-6Z','#ed3844'),
 'fidelity.com':circle('#438132')+path('M2 17 12 8l8 11-9-5 3 4Z')+line('M12 4v3m-5-1 2 2m8-2-2 2M4 10l2 1m14-1-2 1','white',1.1),
 'tradingview.com':path('M1 6h12v12H7v-6H1Zm17 0h6L18 18h-6Z')+dot(15,8,2.3),
 'app.uniswap.org':path('M0 1 10 7Q20 1 23 15l-6-5q4 5 1 13L14 17Q6 20 3 16l3-7Zm8 10 3-1-2 3Z','#ff328f').replace('<path','<path fill-rule="evenodd"')+line('M9 5l1-4 4 4','#ff328f',1.4),
 'pancakeswap.finance':line('M8 12 6 4m10 8 2-8','#7a441e',6)+line('M8 12 6 4m10 8 2-8','#d99750',3.5)+'<ellipse cx="12" cy="15" rx="10" ry="7" fill="#e7a15d" stroke="#7a441e" stroke-width="1.8"/>'+dot(8,15,1.5,'#734020')+dot(16,15,1.5,'#734020'),
 'app.hyperliquid.xyz':path('M1 12C1 2 7 1 10 6q2 4 5 0c8-10 12 17 3 15-3 0-4-7-8-3Q1 26 1 12','#68f7d3'),
 'jup.ag':['#fee775','#9ed980','#54cfb3','#53acde','#7387f4'].map((c,i)=>line(['M8 3q8-3 13 5','M4 6q10-2 18 7','M2 10q10-2 18 7','M3 14q8-1 14 6','M6 19l5 3'][i],c,2.8)).join(''),
 'bithumb.com':line('M6 3v11a7 7 0 1 0 7-7','#ff902f',4)+dot(13,14,2.6,'#ff902f'),
 'upbit.com':box('#1253ca')+line('M6 6v8a5 5 0 0 0 10 0V6m-3 0 3-3 3 3','white',2.6),
 'bitmart.com':path('M4 2h9l6 4-4 4H9v4h6l4 4-6 4H4Z')+path('M14 12l5-4 4 4-4 4Z','#909aa6'),
 'bitpanda.com':box('#64e05f')+path('M4 6h5v12H4ZM11 3h5v9h-5ZM11 14h5v7h-5ZM18 6h3v12h-3Z','#101412'),
 'bingx.com':line('M3 4q9 3 18 16M3 20Q12 7 21 4','#407aff',4)+dot(12,12,3.2,'#101412')+dot(12,12,1.6,'#78a1ff'),
 // Gaming
 'kick.com':path('M2 2h6v7h3V6h3V2h8v6h-4v3h-3v2h3v3h4v6h-8v-4h-3v-3H8v7H2Z','#53fc18'),
 'store.steampowered.com':circle('#184677')+ring(16,8,4.5,'white',1.8)+dot(16,8,2.6)+ring(8,16,3,'white',1.4)+line('M1 13l7 3m1-2 4-5m-2 7 5-4','white',2.7),
 'store.epicgames.com':path('M2 1h20v18l-10 4-10-4Z')+word('EPIC','#111',10,17,9)+word('GAMES','#111',5,16,16),
 'xbox.com/play':xbox,
 'xbox.com/xbox-game-pass':'<g transform="translate(4 0) scale(.67)">'+xbox+'</g>'+word('GAME PASS','white',5.5,23,19),
 'playstation.com':path('M9 1q12 2 10 9-1 4-5 2V6q-1-2-1 1v16l-4-2ZM8 13v2l-4 2 4 1v2q-14-2 0-7Zm6 2q20-2 0 6v-3l6-2-6 1Z'),
 'nintendo.com':'<rect x=".5" y="6" width="23" height="12" rx="6" fill="#e60012"/><rect x="2" y="7.5" width="20" height="9" rx="4.5" fill="none" stroke="white" stroke-width=".9"/>'+word('Nintendo','white',6,17),
 'play.geforcenow.com':path('M9 2h14v20H9Z','#76b900')+path('M1 12q10-14 21-2l-4 3Q10 5 5 12q7 8 15 2l2 2Q10 25 1 12')+path('M7 12q5-5 10 0l-3 2-3-3v5Z'),
 'luna.amazon.com':circle('#8648f5')+path('M16 4Q4 11 20 15 8 25 5 13 4 6 16 4Z'),
 'gog.com':box('#9444ba')+word('gog','white',13,20,10)+word('COM','white',5,13,18),
 'itch.io':path('M4 3h16l3 5q-2 5-5 1-3 4-6 0-3 4-6 0-4 4-5-1ZM3 11h18v10H3Z','#fa5c5c')+path('M6 18l2-5h8l2 5-4-2h-4Z'),
 'roblox.com':'<path fill="white" fill-rule="evenodd" transform="rotate(14 12 12)" d="M2.5 2.5h19v19h-19ZM9 9h6v6H9Z"/>',
 'minecraft.net':path('M2 7 12 2l10 5-10 5Z','#8ac956')+path('M2 7l10 5v11L2 18Z','#84573c')+path('M12 12l10-5v11l-10 5Z','#583a28')+path('M2 7l10 5 10-5v5l-4 2v-2l-4 2v3l-6-3v-2l-3-1v2l-3-2Z','#5c9e32'),
 'battle.net':rotate(3,line('M12 1C2 0-2 15 12 17q9 0 6-7-3-5-10 1','#17bafa',1.6)),
 'ea.com':circle('white')+path('M8 6h9l-2 3H6ZM6 10h8l-2 3H7l-1 2h6l5-9 6 12h-3l-3-6-3 6H1Z','#14171b'),
 'ubisoft.com':line('M5 6C19-6 31 16 15 22 2 26-4 8 11 6c10-2 13 14 1 13-9 0-7-12 1-9q6 2 1 6 0-4-3-3','white',2.3),
 'riotgames.com':path('M1 8 17 2l5 2-1 13h-4l-1-9-1 9h-3l-2-8 1 8H8l-3-7 2 7H4Zm8 11h12v3Z','#ff3746')
 });

 return art;
})();
function platformMark(url){
 const u=new URL(url),host=u.hostname.replace(/^www\./,'');
 return marks[host+u.pathname.replace(/\/$/,'')]||marks[host];
}
function sidebarLogo(url){
 const origin=new URL(url).origin;
 const mark=platformMark(url);
 if(mark)return '<svg class="brandMark" aria-hidden="true" viewBox="0 0 24 24">'+mark+'</svg>';
 const cached=sidebarImages.get(origin);
 if(cached)return '<img alt="" draggable="false" src="'+esc(cached)+'">';
 return icon('vpn');
}
function refreshSidebarIcons(){
 const pinned=new Set(apps().map(([,url])=>new URL(url).origin));
 for(const origin of sidebarImages.keys())if(!pinned.has(origin))sidebarImages.delete(origin);
 for(const origin of requestedIcons)if(!pinned.has(origin))requestedIcons.delete(origin);
 for(const [,url] of apps()){
  const origin=new URL(url).origin;
  if(sidebarImages.has(origin)||requestedIcons.has(origin)||platformMark(url))continue;
  requestedIcons.add(origin);
  send('sidebarIcon',{value:origin});
 }
}
