(function ($) {
    // Sidebar accordion: opening one group closes the others.
    document.addEventListener("show.bs.collapse", function (e) {
        var open = e.target;
        if (!open.closest("#nav-accordion")) return;
        document.querySelectorAll("#nav-accordion .collapse.show").forEach(function (el) {
            if (el === open) return;
            var t = document.querySelector('[href="#' + el.id + '"]');
            if (t) t.click();
        });
    });
    $(function () {
        var v = $.validator;
        if (!v) return;
        v.setDefaults({
            errorClass: "input-validation-error is-invalid",
            validClass: "valid",
            highlight: function (el, err) { $(el).addClass(err).removeClass("valid"); },
            unhighlight: function (el, err) { $(el).removeClass(err); }
        });
        $("form").each(function () {
            var s = $(this).data("validator");
            if (s) { s.settings.errorClass = "input-validation-error is-invalid"; }
        });
    });
})(jQuery);

// Client-side paging (10 rows) for report/list tables that are not paged by the server.
document.addEventListener('DOMContentLoaded', function () {
  document.querySelectorAll('table[data-paginate]').forEach(function (table) {
    var size = 10, body = table.tBodies[0];
    if (!body) return;
    var rows = Array.prototype.slice.call(body.rows);
    var pages = Math.ceil(rows.length / size);
    if (pages <= 1) return;
    var ul = document.createElement('ul');
    ul.className = 'pagination m-0 ms-auto flex-wrap';
    var footer = document.createElement('div');
    footer.className = 'card-footer d-flex align-items-center';
    footer.appendChild(ul);
    var host = table.closest('.table-responsive') || table;
    host.parentNode.insertBefore(footer, host.nextSibling);
    function show(p) {
      rows.forEach(function (r, i) { r.hidden = Math.floor(i / size) !== p; });
      ul.innerHTML = '';
      function add(html, target, disabled, active) {
        var li = document.createElement('li');
        li.className = 'page-item' + (disabled ? ' disabled' : '') + (active ? ' active' : '');
        var a = document.createElement('a');
        a.className = 'page-link'; a.href = '#'; a.innerHTML = html;
        a.addEventListener('click', function (e) { e.preventDefault(); if (!disabled) show(target); });
        li.appendChild(a); ul.appendChild(li);
      }
      add('<i class="ti ti-chevron-left" aria-hidden="true"></i>', p - 1, p === 0);
      for (var i = 0; i < pages; i++) add(String(i + 1), i, false, i === p);
      add('<i class="ti ti-chevron-right" aria-hidden="true"></i>', p + 1, p === pages - 1);
    }
    show(0);
  });
});
