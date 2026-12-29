document.querySelectorAll('[data-permission-matrix] tr').forEach(function (row) {
    var view = row.querySelector('[data-view]');
    var manage = row.querySelector('[data-manage]');
    if (!view || !manage) return;
    function sync() {
        if (manage.checked) view.checked = true;
    }
    manage.addEventListener('change', sync);
    view.addEventListener('click', function (e) {
        if (manage.checked) { e.preventDefault(); view.checked = true; }
    });
    sync();
});
