/* ============================================================
   WinIslands 官网 — site-extras.js
   更新日志 / 文档搜索 / 下载统计
   数据源：data/releases.json、data/docs.json、GitHub Releases API
   ============================================================ */
'use strict';

(function () {
  var REPO = 'JudeKwong/WinIslands';
  var RELEASES_PAGE = 'https://github.com/' + REPO + '/releases';

  function el(tag, cls, text) {
    var n = document.createElement(tag);
    if (cls) n.className = cls;
    if (text != null) n.textContent = text;
    return n;
  }

  function fmtDate(iso) {
    if (!iso) return '';
    var d = new Date(iso + 'T00:00:00+08:00');
    if (isNaN(d.getTime())) return iso;
    return d.getFullYear() + ' 年 ' + (d.getMonth() + 1) + ' 月 ' + d.getDate() + ' 日';
  }

  function fmtNum(n) {
    if (!isFinite(n)) return '—';
    if (n >= 1000000) return (n / 1000000).toFixed(1).replace(/\.0$/, '') + 'M';
    if (n >= 1000) return (n / 1000).toFixed(1).replace(/\.0$/, '') + 'k';
    return String(n);
  }

  /* ---------- 更新日志 ---------- */
  function releaseCard(r) {
    var article = el('article', 'release');
    var head = el('div', 'release-head');
    var meta = el('div', 'release-meta');
    meta.appendChild(el('span', 'release-version', 'v' + r.version));
    var badge = el('span', 'release-badge' + (r.channel === 'beta' ? ' is-beta' : ''), r.channel === 'beta' ? 'Beta' : 'Stable');
    meta.appendChild(badge);
    meta.appendChild(el('time', 'release-date', fmtDate(r.date)));
    head.appendChild(meta);
    head.appendChild(el('h3', 'release-title', r.title || ''));
    article.appendChild(head);

    if (r.summary) article.appendChild(el('p', 'release-summary', r.summary));

    if (r.highlights && r.highlights.length) {
      var ul = el('ul', 'release-list');
      r.highlights.forEach(function (h) { ul.appendChild(el('li', null, h)); });
      article.appendChild(ul);
    }

    var foot = el('div', 'release-foot');
    var a = el('a', 'release-link', 'GitHub Release 详情');
    a.href = r.url || RELEASES_PAGE;
    a.target = '_blank';
    a.rel = 'noopener';
    foot.appendChild(a);
    article.appendChild(foot);
    return article;
  }

  function renderReleases() {
    var host = document.getElementById('releaseList');
    if (!host) return;
    fetch('data/releases.json', { cache: 'no-cache' })
      .then(function (r) { if (!r.ok) throw new Error('HTTP ' + r.status); return r.json(); })
      .then(function (data) {
        var list = (data.releases || []).slice().sort(function (a, b) {
          return String(b.date).localeCompare(String(a.date));
        });
        host.textContent = '';
        list.forEach(function (r) { host.appendChild(releaseCard(r)); });
        var updated = document.getElementById('releaseUpdated');
        if (updated) updated.textContent = data.updated ? '数据更新于 ' + fmtDate(data.updated) : '';
      })
      .catch(function () {
        host.textContent = '';
        var p = el('p', 'release-error');
        p.appendChild(document.createTextNode('更新数据暂时无法加载，请前往 '));
        var a = el('a', null, 'GitHub Releases');
        a.href = RELEASES_PAGE; a.target = '_blank'; a.rel = 'noopener';
        p.appendChild(a);
        p.appendChild(document.createTextNode(' 查看完整日志。'));
        host.appendChild(p);
      });
  }

  /* ---------- 文档搜索 ---------- */
  function renderDocs() {
    var input = document.getElementById('docSearch');
    var results = document.getElementById('docResults');
    var empty = document.getElementById('docEmpty');
    var chips = document.querySelectorAll('[data-doc-query]');
    if (!input || !results) return;

    var index = [];
    var loaded = false;

    function escapeRe(s) { return s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'); }

    function score(doc, terms) {
      var hay = (doc.t + ' ' + doc.s + ' ' + doc.k + ' ' + doc.x).toLowerCase();
      var total = 0;
      for (var i = 0; i < terms.length; i++) {
        var t = terms[i];
        if (!t) continue;
        var at = hay.indexOf(t);
        if (at < 0) return -1;
        total += 1;
        if (doc.t.toLowerCase().indexOf(t) >= 0) total += 3;
        if ((doc.k || '').toLowerCase().indexOf(t) >= 0) total += 2;
      }
      return total;
    }

    function highlight(text, terms) {
      var frag = document.createDocumentFragment();
      if (!terms.length) { frag.appendChild(document.createTextNode(text)); return frag; }
      var re = new RegExp('(' + terms.map(escapeRe).join('|') + ')', 'ig');
      var last = 0, m;
      while ((m = re.exec(text))) {
        if (m.index > last) frag.appendChild(document.createTextNode(text.slice(last, m.index)));
        frag.appendChild(el('mark', null, m[0]));
        last = m.index + m[0].length;
        if (m[0].length === 0) re.lastIndex++;
      }
      if (last < text.length) frag.appendChild(document.createTextNode(text.slice(last)));
      return frag;
    }

    function run() {
      var q = input.value.trim();
      var terms = q.toLowerCase().split(/\s+/).filter(Boolean);
      results.textContent = '';
      if (!terms.length) {
        if (empty) { empty.hidden = false; empty.textContent = '输入关键词，搜索安装、播放器、歌词、上岛 API、插件与故障排查。'; }
        return;
      }
      if (!loaded) {
        if (empty) { empty.hidden = false; empty.textContent = '文档索引加载中…'; }
        return;
      }
      var hits = index.map(function (d) { return { d: d, s: score(d, terms) }; })
        .filter(function (x) { return x.s >= 0; })
        .sort(function (a, b) { return b.s - a.s; })
        .slice(0, 10);
      if (empty) {
        empty.hidden = hits.length > 0;
        empty.textContent = hits.length ? '' : '没有找到与「' + q + '」相关的文档，试试安装、歌词、API 或插件。';
      }
      hits.forEach(function (h) {
        var a = el('a', 'doc-hit');
        a.href = h.d.u;
        if (/^https?:/.test(h.d.u)) { a.target = '_blank'; a.rel = 'noopener'; }
        var top = el('div', 'doc-hit-top');
        top.appendChild(el('span', 'doc-hit-section', h.d.s));
        var title = el('span', 'doc-hit-title');
        title.appendChild(highlight(h.d.t, terms));
        top.appendChild(title);
        a.appendChild(top);
        var desc = el('p', 'doc-hit-desc');
        desc.appendChild(highlight(h.d.x, terms));
        a.appendChild(desc);
        results.appendChild(a);
      });
    }

    fetch('data/docs.json', { cache: 'no-cache' })
      .then(function (r) { if (!r.ok) throw new Error('HTTP ' + r.status); return r.json(); })
      .then(function (data) { index = data.docs || []; loaded = true; run(); })
      .catch(function () {
        loaded = true;
        if (empty) { empty.hidden = false; empty.textContent = '文档索引加载失败，请直接访问 GitHub 上的 README 与 docs 目录。'; }
      });

    var timer = null;
    input.addEventListener('input', function () {
      clearTimeout(timer);
      timer = setTimeout(run, 90);
    });
    input.addEventListener('keydown', function (e) {
      if (e.key === 'Escape') { input.value = ''; run(); input.blur(); }
      if (e.key === 'Enter') {
        var first = results.querySelector('a.doc-hit');
        if (first) { if (first.target === '_blank') window.open(first.href, '_blank', 'noopener'); else location.href = first.href; }
      }
      if (e.key === 'ArrowDown') {
        var first = results.querySelector('a.doc-hit');
        if (first) { e.preventDefault(); first.focus(); }
      }
    });
    Array.prototype.forEach.call(chips, function (chip) {
      chip.addEventListener('click', function () {
        input.value = chip.getAttribute('data-doc-query');
        run();
        input.focus();
      });
    });
    document.addEventListener('keydown', function (e) {
      if (e.key === '/' && document.activeElement !== input && !/^(INPUT|TEXTAREA|SELECT)$/.test(document.activeElement.tagName)) {
        e.preventDefault();
        input.focus();
        input.scrollIntoView({ behavior: 'smooth', block: 'center' });
      }
    });
    run();
  }

  /* ---------- 下载统计（GitHub 公开数据，前端展示，不做遥测） ---------- */
  function renderStats() {
    var totalEl = document.getElementById('statDownloads');
    var latestEl = document.getElementById('statLatest');
    if (!totalEl && !latestEl) return;
    var CACHE_KEY = 'wi-release-stats-v1';
    var shown = false;

    function paint(data) {
      if (data && typeof data.total === 'number') {
        totalEl && (totalEl.textContent = fmtNum(data.total));
        latestEl && (latestEl.textContent = data.latest ? 'v' + data.latest : '—');
        shown = true;
      }
    }

    try {
      var cached = JSON.parse(sessionStorage.getItem(CACHE_KEY) || 'null');
      if (cached && Date.now() - cached.at < 10 * 60 * 1000) paint(cached);
    } catch (e) { /* ignore */ }

    fetch('https://api.github.com/repos/' + REPO + '/releases?per_page=100', {
      headers: { Accept: 'application/vnd.github+json' }
    })
      .then(function (r) { if (!r.ok) throw new Error('HTTP ' + r.status); return r.json(); })
      .then(function (list) {
        if (!Array.isArray(list)) throw new Error('bad payload');
        var total = 0;
        list.forEach(function (rel) {
          (rel.assets || []).forEach(function (a) { total += a.download_count || 0; });
        });
        var latest = list.filter(function (r) { return !r.draft && !r.prerelease; })[0];
        var data = { total: total, latest: latest ? String(latest.tag_name || '').replace(/^v/, '') : '', at: Date.now() };
        paint(data);
        try { sessionStorage.setItem(CACHE_KEY, JSON.stringify(data)); } catch (e) { /* ignore */ }
      })
      .catch(function () {
        if (!shown) {
          totalEl && (totalEl.textContent = '—');
          latestEl && (latestEl.textContent = '—');
        }
      });
  }

  function init() { renderReleases(); renderDocs(); renderStats(); }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
  else init();
})();
