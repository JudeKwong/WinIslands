/* ============================================================
   WinIslands 官网 — main.js
   ============================================================ */
'use strict';

/* ---------- 导航（移动端） ---------- */
(function () {
  const toggle = document.getElementById('navToggle');
  const links = document.getElementById('navLinks');
  if (toggle && links) {
    toggle.addEventListener('click', function () {
      const open = links.classList.toggle('open');
      toggle.setAttribute('aria-expanded', open ? 'true' : 'false');
      toggle.setAttribute('aria-label', open ? '关闭导航' : '打开导航');
    });
    links.addEventListener('click', function (e) {
      if (e.target.tagName === 'A') {
        links.classList.remove('open');
        toggle.setAttribute('aria-expanded', 'false');
      }
    });
  }

  /* 导航滚动时的背景加深 */
  const nav = document.getElementById('nav');
  const onScroll = function () {
    if (nav) nav.classList.toggle('is-scrolled', window.scrollY > 8);
  };
  window.addEventListener('scroll', onScroll, { passive: true });
  onScroll();
})();

/* ---------- 滚动渐入 ---------- */
(function () {
  const els = document.querySelectorAll('.feature, .dl-card, .visual-card, .metrics, .section-head, .release, .code-card, .api-visual');
  if (!('IntersectionObserver' in window)) {
    els.forEach(function (el) { el.classList.add('in'); });
    return;
  }
  els.forEach(function (el) { el.classList.add('reveal'); });
  const io = new IntersectionObserver(function (entries) {
    entries.forEach(function (entry) {
      if (entry.isIntersecting) {
        entry.target.classList.add('in');
        io.unobserve(entry.target);
      }
    });
  }, { threshold: 0.12 });
  els.forEach(function (el) { io.observe(el); });
  // 兜底：极端情况下（如打印、无滚动事件）也要保证内容可见
  window.setTimeout(function () { els.forEach(function (el) { el.classList.add('in'); }); }, 4000);
})();

/* ---------- 灵动岛演示（页面内联演示存在时才启用） ---------- */
(function () {
  var island = document.getElementById('demoIsland');
  var fill = document.getElementById('lyrFill');
  var play = document.getElementById('demoPlay');
  if (!island || !fill) return;

  var pauseSVG = '<svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"><rect x="6" y="4" width="4" height="16" rx="1"/><rect x="14" y="4" width="4" height="16" rx="1"/></svg>';
  var playSVG = '<svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"><polygon points="6 3 20 12 6 21 6 3"/></svg>';

  var playing = true;
  if (play) {
    play.innerHTML = pauseSVG;
    play.addEventListener('click', function (e) {
      e.stopPropagation();
      playing = !playing;
      play.innerHTML = playing ? pauseSVG : playSVG;
    });
  }

  var startTime = null;
  var CYCLE_MS = 9000;
  function frame(ts) {
    if (startTime === null) startTime = ts;
    var t = (ts - startTime) % CYCLE_MS;
    var p = Math.min(1, Math.max(0, t / CYCLE_MS));
    if (playing) {
      fill.style.clipPath = 'inset(0 ' + (100 - p * 100).toFixed(2) + '% 0 0)';
    }
    if (t > CYCLE_MS - 200) startTime = ts;
    requestAnimationFrame(frame);
  }
  requestAnimationFrame(frame);
})();

/* ---------- 页脚年份 ---------- */
(function () {
  const y = document.getElementById('year');
  if (y) y.textContent = new Date().getFullYear();
})();
