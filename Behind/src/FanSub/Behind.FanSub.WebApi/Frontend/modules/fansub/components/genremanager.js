define(["modules/fansub/models/catalogmanager", "modules/fansub/models/genremanager",
    "text!modules/fansub/components/genremanager.html"],
function (CatalogManager, api, template) {
    function GenreManager() {
        CatalogManager(this, {
            lifecycle: true,
            hasDescription: false,
            invalidMessage: "fansub.genres.invalid",
            initialize: function () {},
            clear: function () {},
            unchanged: function () { return true; },
            select: function () {},
            loadError: function () { return null; },
            addFields: function (self, draft) { return draft.name.length <= 100; },
            list: function (page, search, letter, deleted) { return api.list(page, search, deleted); },
            create: function (draft) { return api.create(draft); },
            update: function (id, draft) { return api.update(id, draft); },
            lifecycle: function (id, action, version, lifecycleToken) {
                return api.lifecycle(id, action, version, lifecycleToken);
            }
        });
        this.newGenre = this.newItem;
    }
    return { viewModel: GenreManager, template: template };
});
