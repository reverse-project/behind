using Behind.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Settings;

public static class SettingsActionExtensions
{
    extension(string file)
    {
        public Option<SettingsAction> FindAction(string path) =>
            SettingsAction.All.Find(action =>
                string.Equals(file, action.File, StringComparison.OrdinalIgnoreCase)
                && string.Equals(action.Path, path, StringComparison.OrdinalIgnoreCase));

        public Option<SettingsAction> FindAction(string path, SettingsActionKind kind) =>
            file.FindAction(path).Bind(action => action.Kind == kind ? Some(action) : None);
    }
}
