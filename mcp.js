// One synchronous read in a WebView2 isolated world. Never register a page listener.
(()=>{
 const output=[],seen=new WeakSet();
 let remaining=64000,nodes=16000;
 function write(s){
   const part=s.slice(0,remaining);remaining-=part.length;output.push(part);
 }
 function visit(node,depth){
   if(!node||depth>96||remaining<=0||--nodes<0||seen.has(node))return;
   seen.add(node);
   if(node.nodeType===3){
   if(!node.data.trim()){if(node.data.length)write(' ');return}
   const doc=node.ownerDocument,range=doc.createRange();
   range.selectNodeContents(node);
   const rect=range.getBoundingClientRect(),view=doc.defaultView;
   if(rect.width<1||rect.height<1||rect.right<=0||rect.left>=view.innerWidth||rect.bottom+view.scrollY<=0)return;
   write(node.data.slice(0,remaining).replace(/\s+/g,' '));return}
   let block=false;
   if(node.nodeType===1){
     if(node.matches('script,style,noscript,template,input,textarea,select,option,button,[contenteditable],[hidden],[aria-hidden="true"],[inert]'))return;
     const style=node.ownerDocument.defaultView.getComputedStyle(node);
     if(style.display==='none'||style.visibility==='hidden'||Number(style.opacity)<0.02||
        parseFloat(style.fontSize)===0||style.contentVisibility==='hidden'||style.clip!=='auto'||style.clipPath!=='none')return;
     if(['hidden','clip'].includes(style.overflowX)||['hidden','clip'].includes(style.overflowY)){
       const box=node.getBoundingClientRect();
       if(box.width<=1||box.height<=1)return;
     }
     const tag=node.localName;
     if(tag==='iframe'){
       try{
         const doc=node.contentDocument;
         if(doc&&doc.defaultView.origin===location.origin){write('\n\n');visit(doc.body,depth+1);write('\n\n')}
       }catch{}
       return;
     }
     block=/^(h[1-6]|p|li|br|main|div|section|blockquote|article|tr|pre)$/.test(tag);
     if(block)write('\n');
     if(/^h[1-6]$/.test(tag))write('#'.repeat(Number(tag[1]))+' ');
     if(tag==='li')write('- ');
     if(tag==='blockquote')write('> ');
     if(node.shadowRoot){visit(node.shadowRoot,depth+1);return}
     if(tag==='slot'){
       const assigned=node.assignedNodes();
       if(assigned.length){for(const child of assigned){if(nodes<=0||!remaining)break;visit(child,depth+1)}return}
     }
   }
   for(let child=node.firstChild;child&&remaining>0&&nodes>0;child=child.nextSibling)visit(child,depth+1);
   if(block)write('\n');
 }
 visit(document.body,0);
 return output.join('').replace(/[ \t]+\n/g,'\n').replace(/\n{3,}/g,'\n\n').trim()
})()
