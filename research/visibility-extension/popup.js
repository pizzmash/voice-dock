document.querySelector('#run').onclick = async () => {
  const out = document.querySelector('#result');
  try {
    const [tab] = await chrome.tabs.query({active:true,currentWindow:true});
    const url = new URL(tab.url);
    if (url.origin !== 'https://discord.com' && url.hostname !== '127.0.0.1') {
      out.textContent = 'Discord Web またはローカル検証ページを開いてください。';
      return;
    }
    const [frame] = await chrome.scripting.executeScript({
      target: {tabId: tab.id},
      files: ['count-tracks.js']
    });
    out.textContent = JSON.stringify(frame.result,null,2);
  } catch { out.textContent = 'このタブでは件数を取得できません。'; }
};
