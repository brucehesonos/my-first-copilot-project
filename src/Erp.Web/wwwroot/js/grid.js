// Data grid behaviour for list tables (table[data-grid]):
// sortable headers (whole dataset), a column chooser remembered per browser, and 10-row paging.
(function () {
  var SIZE = 10;
  var T = window.KX || {};
  var tx = function (k, d) { return T[k] || d; };

  function headerText(th) {
    var c = th.cloneNode(true);
    c.querySelectorAll('.visually-hidden, .grid-sort-icon').forEach(function (e) { e.remove(); });
    return c.textContent.trim();
  }

  function cellValue(td) {
    if (!td) return '';
    var v = td.getAttribute('data-sort');
    return v !== null ? v : td.textContent.trim();
  }

  function asNumber(s) {
    if (s === '') return null;
    var t = s.replace(/[,\s%$¥€£]/g, '');
    return /^-?\d+(\.\d+)?$/.test(t) ? parseFloat(t) : NaN;
  }

  function initGrid(table, index) {
    var body = table.tBodies[0];
    var head = table.tHead && table.tHead.rows[0];
    if (!body || !head) return;
    var card = table.closest('.card');
    var serverPager = card && card.querySelector('.pagination');
    var serverFooter = serverPager && serverPager.closest('.card-footer');
    var isServer = !!serverPager;
    var lock = parseInt(table.getAttribute('data-lock') || '1', 10);
    var ths = Array.prototype.slice.call(head.cells);
    var cols = [];
    ths.forEach(function (th, i) {
      var label = headerText(th);
      if (label) cols.push({ i: i, label: label, locked: i < lock });
    });
    var key = 'kx.cols.' + location.pathname + '.' + index;
    var hidden = [];
    try { hidden = JSON.parse(localStorage.getItem(key) || '[]'); } catch (e) { hidden = []; }
    hidden = hidden.filter(function (i) { return cols.some(function (c) { return c.i === i && !c.locked; }); });

    var rows = dataRows();
    var state = { sort: -1, dir: 1, page: 0, loaded: !isServer, loading: false };
    var pager = null;

    function dataRows() {
      return Array.prototype.slice.call(body.rows).filter(function (r) {
        return !(r.cells.length === 1 && r.cells[0].colSpan > 1);
      });
    }

    function applyColumns() {
      var all = Array.prototype.slice.call(table.rows);
      all.forEach(function (r) {
        Array.prototype.forEach.call(r.cells, function (c, i) {
          c.classList.toggle('grid-col-hidden', hidden.indexOf(i) >= 0);
        });
      });
    }

    function ensurePager() {
      if (pager) return pager;
      if (serverFooter) serverFooter.style.display = 'none';
      var ul = document.createElement('ul');
      ul.className = 'pagination m-0 ms-auto flex-wrap';
      var footer = document.createElement('div');
      footer.className = 'card-footer d-flex align-items-center';
      footer.appendChild(ul);
      var host = table.closest('.table-responsive') || table;
      host.parentNode.insertBefore(footer, host.nextSibling);
      pager = { footer: footer, ul: ul };
      return pager;
    }

    function render() {
      var pages = Math.max(1, Math.ceil(rows.length / SIZE));
      state.page = Math.min(state.page, pages - 1);
      rows.forEach(function (r, i) {
        r.hidden = Math.floor(i / SIZE) !== state.page;
        body.appendChild(r);
      });
      applyColumns();
      if (!state.loaded && isServer) return;
      var p = ensurePager();
      p.footer.style.display = pages > 1 ? '' : 'none';
      p.ul.innerHTML = '';
      function add(html, target, disabled, active) {
        var li = document.createElement('li');
        li.className = 'page-item' + (disabled ? ' disabled' : '') + (active ? ' active' : '');
        var a = document.createElement('a');
        a.className = 'page-link'; a.href = '#'; a.innerHTML = html;
        a.addEventListener('click', function (e) { e.preventDefault(); if (!disabled) { state.page = target; render(); } });
        li.appendChild(a); p.ul.appendChild(li);
      }
      add('<i class="ti ti-chevron-left" aria-hidden="true"></i>', state.page - 1, state.page === 0);
      for (var i = 0; i < pages; i++) add(String(i + 1), i, false, i === state.page);
      add('<i class="ti ti-chevron-right" aria-hidden="true"></i>', state.page + 1, state.page === pages - 1);
    }

    function sortRows() {
      var c = state.sort;
      var vals = rows.map(function (r) { return cellValue(r.cells[c]); });
      var numeric = vals.every(function (v) { var n = asNumber(v); return v === '' || (n !== null && !isNaN(n)); })
        && vals.some(function (v) { return v !== ''; });
      var idx = rows.map(function (r, i) { return i; });
      idx.sort(function (a, b) {
        var x = vals[a], y = vals[b], r;
        if (x === '' && y !== '') r = 1;
        else if (y === '' && x !== '') r = -1;
        else if (numeric) r = asNumber(x) - asNumber(y);
        else r = x.localeCompare(y, undefined, { numeric: true, sensitivity: 'base' });
        return r === 0 ? a - b : r * state.dir;
      });
      // blanks stay last in either direction
      rows = idx.map(function (i) { return rows[i]; });
    }

    function markHeaders() {
      cols.forEach(function (col) {
        var th = ths[col.i];
        var icon = th.querySelector('.grid-sort-icon');
        var on = state.sort === col.i;
        th.setAttribute('aria-sort', on ? (state.dir === 1 ? 'ascending' : 'descending') : 'none');
        if (icon) icon.className = 'grid-sort-icon ti ms-1 ' + (on ? (state.dir === 1 ? 'ti-arrow-up' : 'ti-arrow-down') : 'ti-arrows-sort text-secondary opacity-50');
      });
    }

    function loadAll() {
      if (state.loaded) return Promise.resolve();
      var url = new URL(location.href);
      url.searchParams.delete('page');
      url.searchParams.set('all', '1');
      return fetch(url.toString(), { credentials: 'same-origin' })
        .then(function (r) { return r.text(); })
        .then(function (html) {
          var doc = new DOMParser().parseFromString(html, 'text/html');
          var t = doc.querySelectorAll('table[data-grid]')[index];
          if (t && t.tBodies[0]) {
            var fresh = Array.prototype.slice.call(t.tBodies[0].rows).filter(function (r) {
              return !(r.cells.length === 1 && r.cells[0].colSpan > 1);
            }).map(function (r) { return document.importNode(r, true); });
            body.innerHTML = '';
            fresh.forEach(function (r) { body.appendChild(r); });
            rows = fresh;
          }
        })
        .catch(function () { /* keep the visible page if the fetch fails */ })
        .then(function () { state.loaded = true; });
    }

    function sortBy(c) {
      if (state.loading) return;
      state.loading = true;
      loadAll().then(function () {
        state.loading = false;
        if (state.sort === c) state.dir = -state.dir; else { state.sort = c; state.dir = 1; }
        sortRows();
        state.page = 0;
        markHeaders();
        render();
      });
    }

    cols.forEach(function (col) {
      var th = ths[col.i];
      var icon = document.createElement('i');
      icon.className = 'grid-sort-icon ti ti-arrows-sort ms-1 text-secondary opacity-50';
      icon.setAttribute('aria-hidden', 'true');
      th.appendChild(icon);
      th.classList.add('grid-sortable');
      th.setAttribute('tabindex', '0');
      th.setAttribute('role', 'columnheader');
      th.addEventListener('click', function () { sortBy(col.i); });
      th.addEventListener('keydown', function (e) { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); sortBy(col.i); } });
    });

    buildChooser();

    function buildChooser() {
      var optional = cols.filter(function (c) { return !c.locked; });
      if (!optional.length || !card) return;
      var wrap = document.createElement('div');
      wrap.className = 'dropdown grid-columns ms-auto';
      var btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'btn';
      btn.setAttribute('data-bs-toggle', 'dropdown');
      btn.setAttribute('data-bs-auto-close', 'outside');
      btn.setAttribute('aria-expanded', 'false');
      btn.innerHTML = '<i class="ti ti-columns-3 me-1" aria-hidden="true"></i>';
      btn.appendChild(document.createTextNode(tx('columns', 'Columns')));
      var menu = document.createElement('div');
      menu.className = 'dropdown-menu dropdown-menu-end p-2';
      menu.style.minWidth = '12rem';
      cols.forEach(function (col) {
        var label = document.createElement('label');
        label.className = 'form-check dropdown-item m-0';
        var cb = document.createElement('input');
        cb.type = 'checkbox'; cb.className = 'form-check-input';
        cb.checked = hidden.indexOf(col.i) < 0;
        cb.disabled = col.locked;
        cb.addEventListener('change', function () {
          hidden = hidden.filter(function (i) { return i !== col.i; });
          if (!cb.checked) hidden.push(col.i);
          try { localStorage.setItem(key, JSON.stringify(hidden)); } catch (e) { /* storage unavailable */ }
          applyColumns();
        });
        var span = document.createElement('span');
        span.className = 'form-check-label';
        span.textContent = col.label;
        label.appendChild(cb); label.appendChild(span);
        menu.appendChild(label);
      });
      var reset = document.createElement('button');
      reset.type = 'button'; reset.className = 'dropdown-item text-secondary';
      reset.textContent = tx('resetColumns', 'Reset');
      reset.addEventListener('click', function () {
        hidden = [];
        try { localStorage.removeItem(key); } catch (e) { /* storage unavailable */ }
        menu.querySelectorAll('input').forEach(function (i) { i.checked = true; });
        applyColumns();
      });
      menu.appendChild(reset);
      wrap.appendChild(btn); wrap.appendChild(menu);
      var header = card.querySelector('.card-header');
      if (!header) {
        header = document.createElement('div');
        header.className = 'card-header';
        card.insertBefore(header, card.firstChild);
      }
      var form = header.querySelector('form');
      if (form) { form.classList.remove('w-100'); form.classList.add('flex-grow-1'); }
      header.appendChild(wrap);
    }

    if (!isServer) { state.loaded = true; render(); } else { applyColumns(); }
  }

  document.addEventListener('DOMContentLoaded', function () {
    document.querySelectorAll('table[data-grid]').forEach(initGrid);
  });
})();
