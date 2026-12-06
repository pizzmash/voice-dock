(() => {
  const elements = [...document.querySelectorAll('audio,video')];
  const streams = elements.map(element => element.srcObject)
    .filter(stream => stream instanceof MediaStream);
  const tracks = streams.flatMap(stream => stream.getAudioTracks())
    .filter(track => track.readyState === 'live');
  return {
    mediaElements: elements.length,
    streamElements: streams.length,
    uniqueLiveAudioTracks: new Set(tracks.map(track => track.id)).size
  };
})()
