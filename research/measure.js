// Executed in a separate Chromium world in the local test page.
(async (sources) => {
  const ctx = new AudioContext({sampleRate:48000});
  await ctx.resume();
  const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
  const nodes = sources.map(({id,stream}) => {
    if (!(stream instanceof MediaStream)) throw Error('Unreadable DOM track');
    const source = ctx.createMediaStreamSource(stream);
    const gain = ctx.createGain();
    const analyser = ctx.createAnalyser();
    analyser.fftSize = 4096;
    analyser.smoothingTimeConstant = 0;
    source.connect(gain).connect(analyser);
    const bus = ctx.createMediaStreamDestination();
    analyser.connect(bus);
    return {id,gain,analyser,bus};
  }).sort((a,b) => a.id.localeCompare(b.id));
  if (nodes.length !== 2) throw Error('Expected two DOM streams');
  const mix = ctx.createMediaStreamDestination();
  const monitor = ctx.createGain();
  monitor.gain.value = 0.00001; // Keep the test inaudible.
  nodes.forEach(n => { n.gain.connect(mix); n.analyser.connect(monitor); });
  monitor.connect(ctx.destination);
  const read = n => {
    const spectrum = new Float32Array(n.analyser.frequencyBinCount);
    n.analyser.getFloatFrequencyData(spectrum);
    let bin = 0;
    for (let i=1; i<spectrum.length; i++) if(spectrum[i]>spectrum[bin]) bin=i;
    return {id:n.id, hz:bin*ctx.sampleRate/n.analyser.fftSize, dB:spectrum[bin]};
  };
  await sleep(1300);
  const before = nodes.map(read);
  const t0 = ctx.currentTime; nodes[0].gain.gain.setValueAtTime(0.25, ctx.currentTime);
  await sleep(1000);
  const after = nodes.map(read);
  const delta = after.map((v,i) => v.dB-before[i].dB);
  const pass = before.every((v,i) => Math.abs(v.hz-[600,1500][i])<20) &&
    Math.abs(delta[0]+12.04)<1 && Math.abs(delta[1])<1;
  const result = {before,after,delta,pass,elapsedAudioSeconds:ctx.currentTime-t0,outputTracks:[...nodes.map(n=>n.bus),mix].map(n=>n.stream.getAudioTracks().length)};
  await ctx.close();
  return result;
})
