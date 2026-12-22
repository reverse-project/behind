define(["modules/fansub/models/catalogmanager", "modules/fansub/models/genremanager",
    "text!modules/fansub/components/genremanager.html"],
function (CatalogManager, api, template) {
    function GenreManager() {
        CatalogManager(this, {
            hasDescription: false,
            invalidMessage: "fansub.genres.invalid",
            initialize: function () {},
            clear: function () {},
            unchanged: function () { return true; },
            select: function () {},
            loadError: function () { return null; },
            addFields: function (self, draft) { return draft.name.length <= 100; },
            list: function (page, search) { return api.list(page, search); },
            create: function (draft) { return api.create(draft); },
            update: function (id, draft) { return api.update(id, draft); }
        });
        this.newGenre = this.newItem;
    }
    return { viewModel: GenreManager, template: template };
});
