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
