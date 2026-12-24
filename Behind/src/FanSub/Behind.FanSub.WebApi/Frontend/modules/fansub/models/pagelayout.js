define([], function () {
    function frame(start, count) {
        return { start: start, count: count };
    }

    function at(pages, start, mode, isLandscape) {
        if (mode !== "spread" || start === 0 || start + 1 >= pages.length) {
            return Promise.resolve(frame(start, 1));
        }
        return Promise.all([isLandscape(pages[start]), isLandscape(pages[start + 1])])
            .then(function (landscape) {
                return frame(start, landscape[0] || landscape[1] ? 1 : 2);
            });
    }

    function before(pages, start, mode, isLandscape) {
        var last = start - 1;
        if (mode !== "spread" || last <= 1) {
            return Promise.resolve(frame(last, 1));
        }
        return Promise.all([isLandscape(pages[last]), isLandscape(pages[last - 1])])
            .then(function (landscape) {
                return landscape[0] || landscape[1] ? frame(last, 1) : frame(last - 1, 2);
            });
    }

    return { at: at, before: before };
});
