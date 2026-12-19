/* ============================================================
   WinIslands 官网 — main.js
   导航 / 滚动渐入 / 灵动岛歌词动画 / 形态切换
   ============================================================ */
'use strict';

/* ---------- 导航（窄屏抽屉） ---------- */
(function () {
  const toggle = document.getElementById('navToggle');
  const links = document.getElementById('navLinks');
  if (!toggle || !links) return;

  const setOpen = function (open) {
    links.classList.toggle('open', open);
    toggle.setAttribute('aria-expanded', open ? 'true' : 'false');
    toggle.setAttribute('aria-label', open ? '关闭菜单' : '打开菜单');
  };

  setOpen(false);
  toggle.addEventListener('click', function () {
    setOpen(!links.classList.contains('open'));
  });
  links.addEventListener('click', function (e) {
    if (e.target.closest('a')) setOpen(false);
  });
  document.addEventListener('keydown', function (e) {
    if (e.key === 'Escape' && links.classList.contains('open')) {
      setOpen(false);
      toggle.focus();
    }
  });
})();

/* ---------- 导航滚动状态 ---------- */
(function () {
  const nav = document.getElementById('nav');
  if (!nav) return;
  const onScroll = function () {
    nav.classList.toggle('is-scrolled', window.scrollY > 8);
  };
  window.addEventListener('scroll', onScroll, { passive: true });
  onScroll();
})();

/* ---------- 滚动渐入（尊重“减弱动态效果”） ---------- */
(function () {
  const selector = [
    '.act', '.more', '.preview', '.dl-card', '.stats',
    '.highlights', '.release-list', '.search-wrap', '.api-copy', '.api-code', '.specs'
  ].join(',');
  const els = Array.prototype.slice.call(document.querySelectorAll(selector));
  if (!els.length) return;

  const reduce = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  if (reduce || !('IntersectionObserver' in window)) {
    els.forEach(function (el) { el.classList.add('in'); });
    return;
  }

  els.forEach(function (el) { el.classList.add('reveal'); });
  const io = new IntersectionObserver(function (entries) {
    entries.forEach(function (entry) {
      if (!entry.isIntersecting) return;
      entry.target.classList.add('in');
      io.unobserve(entry.target);
    });
  }, { threshold: 0.12, rootMargin: '0px 0px -8% 0px' });
  els.forEach(function (el) { io.observe(el); });
})();

/* ---------- 卡拉 OK 逐字歌词（英雄区） ---------- */
(function () {
  const fill = document.getElementById('lyrFill');
  if (!fill) return;
  const CYCLE_MS = 9000;
  const reduce = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  if (reduce) {
    fill.style.clipPath = 'inset(0 34% 0 0)';
    return;
  }
  let start = null;
  function frame(ts) {
    if (start === null) start = ts;
    const t = (ts - start) % CYCLE_MS;
    const p = Math.min(1, Math.max(0, t / CYCLE_MS));
    fill.style.clipPath = 'inset(0 ' + (100 - p * 100).toFixed(2) + '% 0 0)';
    requestAnimationFrame(frame);
  }
  requestAnimationFrame(frame);
})();

/* ---------- 形态切换（分段控件） ---------- */
(function () {
  const stage = document.getElementById('previewStage');
  if (!stage) return;
  const buttons = Array.prototype.slice.call(document.querySelectorAll('[data-island-state]'));
  const caption = document.getElementById('previewCaption');
  const text = {
    compact: '紧凑态：常驻顶部，只占一行。播放时歌词逐字亮起。',
    expanded: '展开态：点开是一块小面板，封面、进度、逐字歌词与控制都在里面。',
    notice: '通知态：系统事件或第三方推送，读完几秒就自己收起。'
  };

  function apply(state) {
    stage.setAttribute('data-state', state);
    buttons.forEach(function (b) {
      const on = b.getAttribute('data-island-state') === state;
      b.setAttribute('aria-pressed', on ? 'true' : 'false');
    });
    if (caption && text[state]) caption.textContent = text[state];
  }

  buttons.forEach(function (b) {
    b.addEventListener('click', function () {
      apply(b.getAttribute('data-island-state'));
    });
  });
})();

/* ---------- 液态玻璃演示（官网宣传段） ---------- */
(function () {
  const demo = document.getElementById('glassDemo');
  if (!demo) return;
  const caption = document.getElementById('glassCaption');
  const text = {
    off: '关闭：回到改动前的不透明胶囊，不抓屏、也不占 CPU。',
    liquid: '通透：几乎全透的中心 + 宽边沿强透镜 + 可见色散。',
    frosted: '磨砂：更实的底色、弱折射、强模糊，适合白底文档。'
  };
  const buttons = demo.querySelectorAll('[data-glass-mode]');
  const apply = function (mode) {
    demo.setAttribute('data-mode', mode);
    buttons.forEach(function (b) {
      b.setAttribute('aria-pressed', b.getAttribute('data-glass-mode') === mode ? 'true' : 'false');
    });
    if (caption && text[mode]) caption.textContent = text[mode];
  };
  buttons.forEach(function (b) {
    b.addEventListener('click', function () {
      apply(b.getAttribute('data-glass-mode'));
    });
  });
})();
/* ---------- 页脚年份 ---------- */
(function () {
  const y = document.getElementById('year');
  if (y) y.textContent = new Date().getFullYear();
})();