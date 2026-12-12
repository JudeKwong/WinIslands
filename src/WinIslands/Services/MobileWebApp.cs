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
<meta name="theme-color" content="#F2F2F7" media="(prefers-color-scheme: light)">
<meta name="theme-color" content="#000000" media="(prefers-color-scheme: dark)">
<meta name="apple-mobile-web-app-capable" content="yes">
<meta name="apple-mobile-web-app-status-bar-style" content="default">
<meta name="apple-mobile-web-app-title" content="WinIslands">
<meta name="format-detection" content="telephone=no">
<link rel="manifest" href="/manifest.webmanifest">
<link rel="apple-touch-icon" href="/icon.svg">
<title>WinIslands</title>
<style>
:root{
  color-scheme:light dark;
  --bg:#F2F2F7;--card:#FFFFFF;--elev:#FFFFFF;
  --txt:#1D1D1F;--dim:rgba(60,60,67,.73);--faint:rgba(60,60,67,.46);
  --line:rgba(60,60,67,.18);--fill:rgba(120,120,128,.12);--fill-strong:rgba(120,120,128,.20);
  --accent:#0071EC;--accent-hover:#0069DB;--accent-text:#0062CE;
  --ok:#248A3D;--warn:#A05A00;--red:#D70015;--ring:rgba(0,113,236,.18);--warn-soft:rgba(160,90,0,.12);
}
@media (prefers-color-scheme:dark){
  :root{
    --bg:#000000;--card:#1C1C1E;--elev:#2C2C2E;
    --txt:#FFFFFF;--dim:rgba(235,235,245,.60);--faint:rgba(235,235,245,.40);
    --line:rgba(84,84,88,.55);--fill:rgba(120,120,128,.24);--fill-strong:rgba(120,120,128,.36);
    --accent:#0974DF;--accent-hover:#0A84FF;--accent-text:#3F9EFF;
    --ok:#30D158;--warn:#FFB340;--red:#FF6961;--ring:rgba(10,132,255,.28);--warn-soft:rgba(255,179,64,.16);
  }
}
*{box-sizing:border-box;-webkit-tap-highlight-color:transparent}
html,body{height:100%}
body{
  margin:0 auto;max-width:520px;
  padding:calc(20px + env(safe-area-inset-top)) 16px calc(28px + env(safe-area-inset-bottom));
  background:var(--bg);color:var(--txt);
  font:400 16px/1.45 -apple-system,BlinkMacSystemFont,"SF Pro Text","SF Pro Display","Segoe UI Variable Text","Segoe UI","PingFang SC","Microsoft YaHei",sans-serif;
  letter-spacing:-.005em;font-variant-numeric:tabular-nums;
  -webkit-font-smoothing:antialiased;text-rendering:optimizeLegibility;
}
.page-head{display:flex;align-items:center;gap:11px;margin:2px 2px 18px}
.mark{position:relative;width:40px;height:21px;border-radius:999px;background:var(--accent);box-shadow:inset 0 0 0 1px rgba(255,255,255,.18),0 1px 2px rgba(0,122,255,.22);flex:none}
.mark i{position:absolute;border-radius:999px;background:#fff}
.mark i:first-child{left:5px;top:5px;width:11px;height:11px;border-radius:50%;opacity:.98}
.mark i:nth-child(2){left:21px;top:7.5px;width:2.5px;height:6px;opacity:.82}
.mark i:nth-child(3){left:25.5px;top:4px;width:2.5px;height:13px;opacity:.96}
.mark i:nth-child(4){left:30px;top:6px;width:2.5px;height:9px;opacity:.86}
.mark i:nth-child(5){left:34.5px;top:8px;width:2.5px;height:5px;opacity:.74}
h1{font-size:28px;line-height:1.15;letter-spacing:-.03em;margin:0;font-weight:700}
.sub{color:var(--dim);font-size:13px;margin-top:2px}
.card{background:var(--card);border:1px solid var(--line);border-radius:16px;padding:18px;margin-bottom:14px}
.row{display:flex;align-items:center;justify-content:space-between;gap:12px}
.dot{width:9px;height:9px;border-radius:50%;background:var(--faint);display:inline-block;margin-right:7px;vertical-align:1px}
.dot.on{background:var(--ok)}
.muted{color:var(--dim);font-size:14px}
.title{font-size:17px;font-weight:600;letter-spacing:-.01em}
.grid{display:grid;grid-template-columns:repeat(2,1fr);gap:8px;margin-top:16px}
button{
  min-height:46px;padding:11px 16px;border:1px solid transparent;border-radius:12px;
  font:inherit;font-weight:500;color:var(--txt);background:var(--fill);
  cursor:pointer;transition:background .15s ease,transform .15s ease;
}
button:active{background:var(--fill-strong);transform:scale(.985)}
button.primary{background:var(--accent);color:#fff;font-weight:600}
button.primary:active{background:var(--accent-hover)}
button.ghost{background:transparent}
button.ghost:active{background:var(--fill)}
button.danger{color:var(--red);font-weight:500}
.btn-block{width:100%;min-height:50px}
input,textarea{
  width:100%;min-height:46px;margin-bottom:12px;padding:12px 14px;
  font:inherit;font-size:16px;color:var(--txt);background:var(--fill);
  border:1px solid transparent;border-radius:12px;outline:none;
}
textarea{min-height:84px;resize:vertical;line-height:1.45}
input::placeholder,textarea::placeholder{color:var(--faint)}
input:focus,textarea:focus{border-color:var(--accent);box-shadow:0 0 0 3px var(--ring)}
#code{font-size:28px;line-height:1.2;letter-spacing:.3em;text-align:center;padding:14px 10px;font-family:ui-monospace,SFMono-Regular,Menlo,monospace;font-variant-numeric:tabular-nums}
#code::placeholder{font-size:16px;letter-spacing:0;font-family:inherit}
.toast{
  position:fixed;left:50%;bottom:calc(18px + env(safe-area-inset-bottom));transform:translate(-50%,16px);
  max-width:calc(100vw - 40px);padding:11px 16px;border-radius:13px;
  background:var(--elev);color:var(--txt);border:1px solid var(--line);
  box-shadow:0 8px 28px rgba(0,0,0,.18);font-size:14px;
  opacity:0;pointer-events:none;transition:opacity .22s ease,transform .22s ease;
}
.toast.show{opacity:1;transform:translate(-50%,0)}
.hidden{display:none!important}
.chip{display:inline-flex;align-items:center;gap:6px;white-space:nowrap;font-size:12px;font-weight:600;padding:5px 10px;border-radius:999px;border:1px solid var(--line);color:var(--dim);background:var(--fill)}
.chip.on{color:var(--warn);background:var(--warn-soft);border-color:transparent}
:focus-visible{outline:2px solid var(--accent);outline-offset:3px}
@media (prefers-reduced-motion:reduce){*{transition:none!important;animation:none!important}}
</style>
</head>
<body>
<header class="page-head">
  <span class="mark" aria-hidden="true"><i></i><i></i><i></i><i></i><i></i></span>
  <div>
    <h1>WinIslands</h1>
    <div class="sub">手机遥控 · 与本机同一 Wi-Fi</div>
  </div>
</header>

<section id="pairCard" class="card hidden">
  <div class="title" style="margin-bottom:8px">配对这台 iPhone / Android</div>
  <div class="muted" style="margin-bottom:16px">在电脑上打开 设置 → 上岛 API → 生成配对码，然后输入到下面。</div>
  <input id="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" placeholder="6 位配对码" aria-label="6 位配对码">
  <button class="primary btn-block" onclick="pair()">连接</button>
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
    <div class="row" style="margin-top:16px">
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
    <div class="title" style="margin-bottom:14px">推送到灵动岛</div>
    <input id="pushTitle" placeholder="标题" maxlength="80" aria-label="标题">
    <textarea id="pushBody" rows="2" placeholder="内容（可选）" maxlength="240" aria-label="内容"></textarea>
    <button class="primary btn-block" onclick="push()">发送</button>
  </div>

  <div class="card">
    <div class="row">
      <span class="muted" id="deviceInfo">—</span>
      <button class="ghost danger" style="min-height:44px;padding:8px 12px" onclick="unpair()">解除配对</button>
    </div>
  </div>
</section>

<div class="toast" id="toast" role="status" aria-live="polite"></div>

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
  "background_color": "#F2F2F7",
  "theme_color": "#0071EC",
  "icons": [{ "src": "/icon.svg", "sizes": "any", "type": "image/svg+xml", "purpose": "any maskable" }]
}
""";

    public const string Icon = """
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512"><rect width="512" height="512" rx="116" fill="#1C1C1E"/><rect x="96" y="196" width="320" height="120" rx="60" fill="#0A84FF"/><circle cx="160" cy="256" r="32" fill="#fff" opacity=".97"/><rect x="232" y="236" width="22" height="40" rx="11" fill="#fff" opacity=".82"/><rect x="272" y="218" width="22" height="76" rx="11" fill="#fff" opacity=".96"/><rect x="312" y="227" width="22" height="58" rx="11" fill="#fff" opacity=".86"/><rect x="352" y="241" width="22" height="30" rx="11" fill="#fff" opacity=".74"/></svg>
""";
}
