(() => {
  const KEY = '__PX_TRANSCRIPT_KEY__';
  if (Object.prototype.hasOwnProperty.call(window, KEY)) {
    // The host only injects once per random key. An existing value means the page tampered with it.
    try { window[KEY]?.stop?.(); } catch {}
    return {status:'Transcript blocked by the page. Reopen Transcript.'};
  }
  function videos(doc) {
    const found = [...doc.querySelectorAll('video')];
    for (const frame of doc.querySelectorAll('iframe')) {
      try { if (frame.contentDocument) found.push(...videos(frame.contentDocument)); } catch {}
    }
    return found;
  }
  const candidates = videos(document);
  const video = candidates.find(v => !v.paused && !v.ended) ||
    candidates.find(v => v.readyState > 0) || candidates[0];
  if (!video) return {status:'No accessible video. Open the video directly and start playback.'};
  const source = video.currentSrc;
  const tracks = [...video.textTracks].filter(t => ['captions','subtitles'].includes(t.kind));
  const track = tracks.find(t => t.mode === 'showing') || tracks.find(t=>t.cues?.length) || tracks[0];
  const enable = track?.mode === 'disabled';
  if (enable) track.mode = 'hidden';
  let context, stream, processor, input, buffer=[], start=0, size=0, last=0;
  let mode = 'Looking for captions', active = true, audioTried = false;
  let position = 0, queue = [], lastPoll = performance.now();
  function releaseAudio() {
    if (processor) { processor.onaudioprocess=null; processor.disconnect(); }
    input?.disconnect();
    stream?.getTracks().forEach(t => t.stop());
    if (context && context.state !== 'closed') context.close().catch(()=>{});
    processor=input=context=stream=null;
    size=0; buffer=[];
  }
  function flush() {
    if (size >= 1600) {
      const pcm = new Int16Array(size);
      let offset=0;
      for (const chunk of buffer) {pcm.set(chunk,offset); offset+=chunk.length;}
      const bytes=new Uint8Array(pcm.buffer);
      let raw='';
      for(let i=0;i<bytes.length;i+=8192) raw+=String.fromCharCode(...bytes.subarray(i,i+8192));
      if (queue.length>=4) {queue.shift(); mode='Recognition is behind. Some audio was skipped.';}
      queue.push({at:start,pcm:btoa(raw)});
    }
    size=0; buffer=[];
  }
  function audio() {
    audioTried=true;
    try {
      stream=video.captureStream();
      const channels=stream.getAudioTracks();
      if (!channels.length) throw Error();
      context=new AudioContext({sampleRate:16000});
      if (context.sampleRate!==16000) throw Error();
      input=context.createMediaStreamSource(new MediaStream(channels));
      processor=context.createScriptProcessor(4096,1,1);
      processor.onaudioprocess=e=>{
        if (!active || source!==video.currentSrc || video.paused || video.seeking || video.readyState<3) return;
        const samples=e.inputBuffer.getChannelData(0);
        if (size && Math.abs(video.currentTime-last)>1) flush();
        if (!size) start=Math.max(0,video.currentTime-e.inputBuffer.duration*video.playbackRate);
        last=video.currentTime;
        buffer.push(Int16Array.from(samples,x=>Math.round(Math.min(1,Math.max(-1,x))*32767)));
        size+=samples.length;
        if (size>=96000) flush();
      };
      input.connect(processor); processor.connect(context.destination);
      context.resume().catch(()=>{});
      mode='Local speech recognition · keep the video playing';
    } catch { releaseAudio(); mode='Player audio unavailable. Enable captions or open the original video.'; }
  }
  const began=performance.now();
  const watchdog=setInterval(()=>{if(performance.now()-lastPoll>30000) api.stop();},5000);
  const api={
    stop() {
      active=false; clearInterval(watchdog); releaseAudio(); queue=[];
      if(enable && track.mode==='hidden') track.mode='disabled';
      // The handle is non-configurable, so it stays in place but inert after stop.
    },
    seek(seconds) {
      if(active && source===video.currentSrc && Number.isFinite(seconds)) {
        video.currentTime=seconds; video.play().catch(()=>{});
      }
    },
    poll() {
      lastPoll=performance.now();
      if(!active || !video.isConnected || source!==video.currentSrc) {
        api.stop(); return {status:'Video changed. Reopen Transcript.'};
      }
      if(track?.cues?.length) {
        if(context) {releaseAudio();queue=[];}
        const rows=[];
        while(position<track.cues.length && rows.length<150) {
          const cue=track.cues[position++];
          rows.push([cue.startTime,(cue.getCueAsHTML?.().textContent || cue.text || '').slice(0,1600)]);
        }
        return {status:'Video captions',rows};
      }
      if(!audioTried && lastPoll-began>1500 && !video.paused && video.readyState>=2) audio();
      if(video.paused && size) flush();
      const status=video.paused?'Play the video to transcribe audio':context?.state==='suspended'?'Click play in the video to enable audio':mode;
      return {status,...queue.shift()};
    }
  };
  Object.freeze(api);
  Object.defineProperty(window, KEY, {value: api, writable: false, enumerable: false, configurable: false});
  return api.poll();
})()
