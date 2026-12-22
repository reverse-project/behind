define(["modules/fansub/models/catalogmanager", "modules/fansub/models/aliasmanager",
    "text!modules/fansub/components/aliasmanager.html"],
function (CatalogManager, api, template) {
    function AliasManager(params) {
        var propertyId = params.propertyId;
        var workId = params.workId;
        var workScoped = workId !== undefined && workId !== null;
        var ownerScope = workScoped ? 1 : 0;
        var ownerId = workScoped ? workId : propertyId;
        var guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
        this.ownerId = ownerId;
        this.ownerScope = ownerScope;
        this.backUrl = "#/manage/fansub/intellectual-properties"
            + (workScoped ? "/" + encodeURIComponent(propertyId) + "/works" : "");
        CatalogManager(this, {
            hasDescription: false,
            searchable: true,
            invalidMessage: "fansub.aliases.invalid",
            initialize: function () {},
            clear: function () {},
            unchanged: function () { return true; },
            select: function () {},
            loadError: function () {
                return guid.test(propertyId) && (!workScoped || guid.test(workId)) ? null : "fansub.aliases.invalidOwner";
            },
            addFields: function (self, draft) {
                draft.ownerId = ownerId;
                draft.ownerScope = ownerScope;
                return true;
            },
            list: function (page, search) { return api.list(ownerScope, ownerId, page, search); },
            create: function (draft) { return api.create(draft); },
            update: function (id, draft) { return api.update(id, draft); }
        });
        this.newAlias = this.newItem;
    }
    return { viewModel: AliasManager, template: template };
});
