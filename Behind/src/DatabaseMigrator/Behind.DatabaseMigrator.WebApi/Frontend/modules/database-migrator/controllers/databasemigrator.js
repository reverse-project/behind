define(["controllers/controller", "text!modules/database-migrator/views/databasemigrator.html", "modules/database-migrator/viewmodels/databasemigrator"], function (createController, view, ViewModel) {
    return createController(view, ViewModel);
});
