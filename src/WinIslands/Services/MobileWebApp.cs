using System;

namespace WinIslands.Services;

/// <summary>
/// Built-in mobile companion web app (Android / iOS browser, installable to the home screen).
/// Served by <see cref="IslandApiServer"/> on the LAN; all API calls still require the
/// per-device token issued by the 6-digit pairing flow.
/// </summary>
public static class MobileWebApp
{
    public const string Html = """
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover">
<meta name="theme-color" content="#0b0b0f">
<meta name="apple-mobile-web-app-capable" content="yes">
<meta name="apple-mobile-web-app-status-bar-style" content="black-translucent">
<meta name="apple-mobile-web-app-title" content="WinIslands">
<link rel="manifest" href="/manifest.webmanifest">
<link rel="apple-touch-icon" href="/icon.svg">
<title>WinIslands</title>
<style>
:root{--bg:#0b0b0f;--card:rgba(255,255,255,.07);--line:rgba(255,255,255,.12);--txt:#f5f5f7;--dim:#a1a1a6;--accent:#0a84ff;--ok:#30d158;--warn:#ff9f0a;}
*{box-sizing:border-box;-webkit-tap-highlight-color:transparent}
html,body{margin:0;height:100%}
body{background:radial-gradient(120% 80% at 50% -10%,#1c1c22 0%,var(--bg) 55%);color:var(--txt);
font:15px/1.45 -apple-system,BlinkMacSystemFont,"SF Pro Text","Segoe UI",system-ui,sans-serif;
padding:calc(16px + env(safe-area-inset-top)) 16px calc(24px + env(safe-area-inset-bottom));max-width:520px;margin:0 auto}
h1{font-size:26px;letter-spacing:-.02em;margin:4px 0 2px;font-weight:700}
.sub{color:var(--dim);font-size:13px;margin-bottom:18px}
.card{background:var(--card);border:1px solid var(--line);border-radius:22px;padding:16px;margin-bottom:14px;}
.row{display:flex;align-items:center;justify-content:space-between;gap:12px}
.dot{width:9px;height:9px;border-radius:50%;background:#5a5a60;display:inline-block;margin-right:7px;vertical-align:1px}
.dot.on{background:var(--ok);box-shadow:0 0 10px rgba(48,209,88,.7)}
.muted{color:var(--dim);font-size:13px}
.title{font-size:17px;font-weight:600;letter-spacing:-.01em}
.grid{display:grid;grid-template-columns:repeat(2,1fr);gap:10px;margin-top:14px}
button{font:inherit;color:var(--txt);background:rgba(255,255,255,.09);border:1px solid var(--line);border-radius:16px;padding:13px 12px;font-weight:600;cursor:pointer;transition:transform .12s ease,background .2s ease}
button:active{transform:scale(.97);background:rgba(255,255,255,.16)}
button.primary{background:var(--accent);border-color:transparent}
button.ghost{background:transparent}
input,textarea{width:100%;font:inherit;color:var(--txt);background:rgba(255,255,255,.06);border:1px solid var(--line);border-radius:14px;padding:12px 14px;margin-bottom:10px;outline:none}
input:focus,textarea:focus{border-color:var(--accent)}
#code{font-size:24px;letter-spacing:.35em;text-align:center;font-family:ui-monospace,SFMono-Regular,Menlo,monospace}
.toast{position:fixed;left:50%;bottom:calc(18px + env(safe-area-inset-bottom));transform:translate(-50%,20px);background:#2c2c30;border:1px solid var(--line);border-radius:14px;padding:10px 16px;font-size:13px;opacity:0;pointer-events:none;transition:.25s}
.toast.show{opacity:1;transform:translate(-50%,0)}
.hidden{display:none!important}
.chip{display:inline-flex;align-items:center;gap:6px;font-size:12px;padding:5px 10px;border-radius:999px;border:1px solid var(--line);color:var(--dim)}
.chip.on{color:#0b0b0f;background:var(--warn);border-color:transparent;font-weight:600}
</style>
</head>
<body>
<h1>WinIslands</h1>
<div class="sub">手机遥控 · 与本机同一 Wi-Fi</div>

<section id="pairCard" class="card hidden">
  <div class="title" style="margin-bottom:10px">配对这台 iPhone / Android</div>
  <div class="muted" style="margin-bottom:12px">在电脑上打开 设置 → 上岛 API → 生成配对码，然后输入到下面。</div>
  <input id="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" placeholder="6 位配对码">
  <button class="primary" style="width:100%" onclick="pair()">连接</button>
</section>

<section id="main" class="hidden">
  <div class="card">
    <div class="row">
      <div>
        <div class="title" id="mediaTitle">未在播放</div>
        <div class="muted" id="mediaArtist">—</div>
      </div>
      <span class="chip" id="dndChip">勿扰</span>
    </div>
    <div class="row" style="margin-top:12px">
      <span class="muted"><span class="dot" id="dot"></span><span id="connText">连接中…</span></span>
      <span class="muted" id="pageText">—</span>
    </div>
    <div class="grid">
      <button onclick="act('prev-page')">上一页</button>
      <button onclick="act('next-page')">下一页</button>
      <button onclick="act('toggle-dnd')">切换勿扰</button>
      <button onclick="act('toggle-visible')">显示 / 隐藏</button>
    </div>
  </div>

  <div class="card">
    <div class="title" style="margin-bottom:12px">推送到灵动岛</div>
    <input id="pushTitle" placeholder="标题" maxlength="80">
    <textarea id="pushBody" rows="2" placeholder="内容（可选）" maxlength="240"></textarea>
    <button class="primary" style="width:100%" onclick="push()">发送</button>
  </div>

  <div class="card">
    <div class="row">
      <span class="muted" id="deviceInfo">—</span>
      <button class="ghost" style="padding:8px 12px" onclick="unpair()">解除配对</button>
    </div>
  </div>
</section>

<div class="toast" id="toast"></div>

<script>
const KEY='winislands.token';
const token=()=>localStorage.getItem(KEY)||'';
const $=id=>document.getElementById(id);
let toastTimer=0;
function toast(msg){const t=$('toast');t.textContent=msg;t.classList.add('show');clearTimeout(toastTimer);toastTimer=setTimeout(()=>t.classList.remove('show'),2200);}
function headers(){const h={'Content-Type':'application/json'};if(token())h['X-WinIslands-Token']=token();return h;}
async function api(path,opts){const r=await fetch(path,Object.assign({headers:headers()},opts||{}));if(r.status===401){localStorage.removeItem(KEY);show();throw new Error('unauthorized');}return r;}
async function pair(){
  const code=$('code').value.trim();
  if(code.length!==6){toast('请输入 6 位配对码');return;}
  try{
    const r=await fetch('/v1/pair',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({code,device_name:navigator.userAgent.includes('iPhone')?'iPhone':(navigator.userAgent.includes('Android')?'Android':'Mobile')})});
    const j=await r.json();
    if(!r.ok){toast(j.error==='too_many_attempts'?'尝试次数过多，请重新生成配对码':'配对码无效或已过期');return;}
    localStorage.setItem(KEY,j.token);localStorage.setItem('winislands.device',j.name||'');
    toast('配对成功');show();poll();
  }catch(e){toast('无法连接电脑');}
}
function unpair(){localStorage.removeItem(KEY);show();}
function show(){
  const has=!!token();
  $('main').classList.toggle('hidden',!has);
  $('pairCard').classList.toggle('hidden',has);
}
async function poll(){
  if(!token())return;
  try{
    const r=await api('/v1/status');const s=await r.json();
    $('dot').classList.add('on');$('connText').textContent=s.visible?'灵动岛显示中':'已隐藏';
    $('mediaTitle').textContent=s.has_media&&s.title?s.title:'未在播放';
    $('mediaArtist').textContent=s.has_media?(s.artist||'—'):'—';
    $('pageText').textContent=s.page||'—';
    $('dndChip').classList.toggle('on',!!s.do_not_disturb);
    $('deviceInfo').textContent=(localStorage.getItem('winislands.device')||'已配对')+' · '+(s.active_pushes??0)+' 条通知';
  }catch(e){$('dot').classList.remove('on');$('connText').textContent='连接已断开';}
}
async function act(action){
  try{const r=await api('/v1/action',{method:'POST',body:JSON.stringify({action})});if(r.ok)toast('已执行');else toast('执行失败');poll();}catch(e){toast('连接已断开');}
}
async function push(){
  const title=$('pushTitle').value.trim();
  if(!title){toast('请填写标题');return;}
  try{
    const body=$('pushBody').value.trim();
    const r=await api('/v1/island/push',{method:'POST',body:JSON.stringify({title,body,icon:'\uE7F4',duration_seconds:20})});
    if(r.ok){toast('已推送');$('pushTitle').value='';$('pushBody').value='';}else toast('推送失败');
  }catch(e){toast('连接已断开');}
}
show();poll();setInterval(poll,5000);
</script>
</body>
</html>
""";

    public const string Manifest = """
{
  "name": "WinIslands Remote",
  "short_name": "WinIslands",
  "start_url": "/",
  "display": "standalone",
  "background_color": "#0b0b0f",
  "theme_color": "#0b0b0f",
  "icons": [{ "src": "/icon.svg", "sizes": "any", "type": "image/svg+xml", "purpose": "any maskable" }]
}
""";

    public const string Icon = """
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#0a84ff"/><stop offset="1" stop-color="#5e5ce6"/></linearGradient></defs><rect width="512" height="512" rx="116" fill="#0b0b0f"/><rect x="96" y="196" width="320" height="120" rx="60" fill="url(#g)"/></svg>
""";
}
