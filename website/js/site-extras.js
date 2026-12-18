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
  var allReleases = [];
  var releasesLoaded = false;
  var releaseLang = 'zh';
  var releaseSearchBound = false;

  function releaseCopy() {
    return releaseLang === 'en'
      ? {
          stable: 'Stable',
          beta: 'Beta',
          detail: 'View on GitHub',
          updated: 'Data updated: ',
          loading: 'Loading release notes…',
          empty: 'No matching releases.',
          loadError: 'Release data is temporarily unavailable. Open ',
          loadErrorTail: ' to view the full changelog.',
          placeholder: 'Search versions, titles, or keywords…'
        }
      : {
          stable: 'Stable',
          beta: 'Beta',
          detail: 'GitHub Release 详情',
          updated: '数据更新于 ',
          loading: '正在加载更新日志…',
          empty: '没有匹配的版本。',
          loadError: '更新数据暂时无法加载，请前往 ',
          loadErrorTail: ' 查看完整日志。',
          placeholder: '搜索版本、标题或关键词…'
        };
  }

  function releaseText(r, field) {
    if (releaseLang === 'en') {
      var en = r[field + 'En'];
      if (en != null && en !== '') return en;
    }
    return r[field] || '';
  }

  function releaseHighlights(r) {
    if (releaseLang === 'en' && Array.isArray(r.highlightsEn)) return r.highlightsEn;
    return Array.isArray(r.highlights) ? r.highlights : [];
  }

  function releaseMatches(r, terms) {
    if (!terms.length) return true;
    var hay = [
      r.version, r.title, r.summary, r.date,
      Array.isArray(r.highlights) ? r.highlights.join(' ') : '',
      r.titleEn, r.summaryEn,
      Array.isArray(r.highlightsEn) ? r.highlightsEn.join(' ') : ''
    ].join(' ').toLowerCase();
    return terms.every(function (term) { return hay.indexOf(term) >= 0; });
  }

  function releaseCard(r) {
    var copy = releaseCopy();
    var article = el('article', 'release');
    var head = el('div', 'release-head');
    var meta = el('div', 'release-meta');
    meta.appendChild(el('span', 'release-version', 'v' + r.version));
    var badge = el('span', 'release-badge' + (r.channel === 'beta' ? ' is-beta' : ''), r.channel === 'beta' ? copy.beta : copy.stable);
    meta.appendChild(badge);
    meta.appendChild(el('time', 'release-date', fmtDate(r.date)));
    head.appendChild(meta);
    var title = releaseText(r, 'title');
    head.appendChild(el('h3', 'release-title', title || ('v' + r.version)));
    article.appendChild(head);

    var summary = releaseText(r, 'summary');
    if (summary) article.appendChild(el('p', 'release-summary', summary));

    var highlights = releaseHighlights(r);
    if (highlights.length) {
      var ul = el('ul', 'release-list');
      highlights.forEach(function (h) {
        ul.appendChild(el('li', null, String(h).replace(/^[\p{Extended_Pictographic}\uFE0F\u200D]+\s*/u, '')));
      });
      article.appendChild(ul);
    }

    var foot = el('div', 'release-foot');
    var a = el('a', 'release-link', copy.detail);
    a.href = r.url || RELEASES_PAGE;
    a.target = '_blank';
    a.rel = 'noopener';
    foot.appendChild(a);
    article.appendChild(foot);
    return article;
  }

  function renderReleaseList() {
    var host = document.getElementById('releaseList');
    if (!host || !releasesLoaded) return;
    var input = document.getElementById('releaseSearch');
    var copy = releaseCopy();
    if (input) input.placeholder = copy.placeholder;
    var q = input ? input.value.trim().toLowerCase() : '';
    var terms = q ? q.split(/\s+/) : [];
    var list = allReleases.filter(function (r) { return releaseMatches(r, terms); });
    host.textContent = '';
    if (!list.length) {
      host.appendChild(el('p', 'release-no-results', copy.empty));
      return;
    }
    list.forEach(function (r) { host.appendChild(releaseCard(r)); });
  }

  function renderReleases() {
    var host = document.getElementById('releaseList');
    if (!host) return;
    fetch('data/releases.json', { cache: 'no-cache' })
      .then(function (r) { if (!r.ok) throw new Error('HTTP ' + r.status); return r.json(); })
      .then(function (data) {
        allReleases = (data.releases || []).slice().sort(function (a, b) {
          return String(b.date).localeCompare(String(a.date));
        });
        releasesLoaded = true;
        renderReleaseList();
        var updated = document.getElementById('releaseUpdated');
        if (updated) {
          updated.setAttribute('data-updated-date', data.updated || '');
          updated.textContent = data.updated ? releaseCopy().updated + fmtDate(data.updated) : '';
        }
      })
      .catch(function () {
        releasesLoaded = true;
        host.textContent = '';
        var copy = releaseCopy();
        var p = el('p', 'release-error');
        p.appendChild(document.createTextNode(copy.loadError));
        var a = el('a', null, 'GitHub Releases');
        a.href = RELEASES_PAGE; a.target = '_blank'; a.rel = 'noopener';
        p.appendChild(a);
        p.appendChild(document.createTextNode(copy.loadErrorTail));
        host.appendChild(p);
      });

    if (!releaseSearchBound) {
      releaseSearchBound = true;
      var input = document.getElementById('releaseSearch');
      if (input) {
        var timer = null;
        input.addEventListener('input', function () {
          clearTimeout(timer);
          timer = setTimeout(renderReleaseList, 80);
        });
        input.addEventListener('keydown', function (e) {
          if (e.key === 'Escape') {
            input.value = '';
            renderReleaseList();
            input.blur();
          }
        });
      }
      var langButtons = document.querySelectorAll('[data-release-lang]');
      Array.prototype.forEach.call(langButtons, function (button) {
        button.addEventListener('click', function () {
          var next = button.getAttribute('data-release-lang') === 'en' ? 'en' : 'zh';
          if (next === releaseLang) return;
          releaseLang = next;
          Array.prototype.forEach.call(langButtons, function (b) {
            var active = b.getAttribute('data-release-lang') === next;
            b.classList.toggle('is-active', active);
            b.setAttribute('aria-pressed', active ? 'true' : 'false');
          });
          var updated = document.getElementById('releaseUpdated');
          if (updated && releasesLoaded && allReleases.length) {
            var raw = updated.getAttribute('data-updated-date');
            if (raw) updated.textContent = releaseCopy().updated + fmtDate(raw);
          }
          var recommend = document.querySelector('.dl-recommend[data-recommend-label]');
          if (recommend) recommend.textContent = next === 'en' ? 'Recommended for your device' : '为当前设备推荐';
          renderReleaseList();
        });
      });
    }
  }

  /* ---------- 下载推荐 ---------- */
  function initPlatformRecommendation() {
    var cards = document.querySelectorAll('.dl-card[data-os]');
    if (!cards.length) return;
    var platform = '';
    var arch = '';
    var nav = navigator;
    var ua = (nav && nav.userAgent) || '';
    var platformHint = (nav && (nav.userAgentData && nav.userAgentData.platform || nav.platform)) || '';

    if (/Mac/i.test(platformHint) || /Macintosh/i.test(ua)) {
      platform = 'macos';
      arch = /arm64|aarch64/i.test(ua) ? 'arm64' : '';
      if (!arch) {
        try {
          var gl = document.createElement('canvas').getContext('webgl');
          var ext = gl && gl.getExtension('WEBGL_debug_renderer_info');
          var renderer = ext ? gl.getParameter(ext.UNMASKED_RENDERER_WEBGL) : '';
          if (/Apple\s+(M\d+|GPU)/i.test(renderer)) arch = 'arm64';
          else if (/Intel|AMD|Radeon/i.test(renderer)) arch = 'x64';
        } catch (e) { /* ignore */ }
      }
      if (!arch) arch = 'arm64';
    } else if (/Win/i.test(platformHint) || /Windows/i.test(ua)) {
      platform = 'windows';
    }

    if (!platform) return;
    var target = null;
    Array.prototype.forEach.call(cards, function (card) {
      if (target) return;
      if (card.getAttribute('data-os') !== platform) return;
      var cardArch = card.getAttribute('data-arch');
      if (!cardArch || cardArch === arch) target = card;
    });
    if (!target) return;
    target.classList.add('is-recommended');
    var badge = el('span', 'dl-recommend', releaseLang === 'en' ? 'Recommended for your device' : '为当前设备推荐');
    badge.setAttribute('data-recommend-label', '1');
    var icon = target.querySelector('.dl-icon');
    var os = target.querySelector('.dl-os');
    var anchor = os || icon;
    if (anchor && anchor.parentNode) anchor.parentNode.insertBefore(badge, anchor.nextSibling);
    else if (icon && icon.parentNode) icon.parentNode.insertBefore(badge, icon.nextSibling);
    else target.insertBefore(badge, target.firstChild);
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

  function init() { renderReleases(); initPlatformRecommendation(); renderDocs(); renderStats(); }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
  else init();
})();
