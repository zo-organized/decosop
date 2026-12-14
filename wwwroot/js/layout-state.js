// Small helpers for LayoutState and the header's user menu. Choices live in cookies (not
// localStorage) so the server knows them when it first draws the page.
window.decoLayout = {
    setCookie: function (name, value) {
        var maxAge = value ? 60 * 60 * 24 * 365 * 5 : 0;   // empty value = forget it
        document.cookie = name + '=' + encodeURIComponent(value || '') + '; path=/; max-age=' + maxAge + '; SameSite=Lax';
    },

    // After a pick in a list column: the page starts at its top, and the list moves only when the
    // picked item is out of sight (opened from a link or Back, not clicked).
    showPick: function (listSelector) {
        window.scrollTo(0, 0);
        var list = document.querySelector(listSelector);
        var items = list ? Array.from(list.querySelectorAll('li.active')) : [];   // an exception is listed twice
        if (items.length === 0) return;
        var box = list.getBoundingClientRect();
        var head = list.querySelector('.list-panel-head');
        var top = box.top + (head ? head.offsetHeight : 0);   // the heading stays over the list
        var middles = items.map(function (li) { var r = li.getBoundingClientRect(); return (r.top + r.bottom) / 2; });
        if (middles.some(function (y) { return y >= top && y <= box.bottom; })) return;
        list.scrollTop += middles[0] - (top + box.bottom) / 2;
    }
};
