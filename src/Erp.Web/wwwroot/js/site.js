(function ($) {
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
