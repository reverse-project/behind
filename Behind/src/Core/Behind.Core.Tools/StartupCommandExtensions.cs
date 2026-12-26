using System.CommandLine;
using Behind.Common.Modules;

namespace Behind.Core.Tools;

public static class StartupCommandExtensions
{
    extension(RootCommand root)
    {
        public RootCommand AddStartupCommands(ModuleCatalog catalog)
        {
            var dataDirectory = new Option<string>("--data-directory", "-d")
            {
                Description = "Data directory that holds the certificate, the data protection keys and the database",
                DefaultValueFactory = _ => "data"
            };
            var configDirectory = new Option<string>("--config-directory", "-c")
            {
                Description = "Directory where core and installed module configuration files are generated",
                DefaultValueFactory = _ => "."
            };
            var issuer = new Option<string>("--issuer")
            {
                Description = "JWT issuer",
                DefaultValueFactory = _ => StartupSetupRequest.DefaultIssuer
            };
            var audience = new Option<string>("--audience")
            {
                Description = "JWT audience",
                DefaultValueFactory = _ => StartupSetupRequest.DefaultAudience
            };
            var frontendUrl = new Option<string>("--frontend-url")
            {
                Description = "Public URL of the site written to Frontend:Url (used in email links, passkeys and OIDC)",
                DefaultValueFactory = _ => StartupSetupRequest.DefaultFrontendUrl
            };
            var emailConfirmation = new Option<bool>("--email-confirmation")
            {
                Description = "Require email confirmation (needs a configured email sender)"
            };
            var prompt = new Option<bool>("--prompt", "-p")
            {
                Description = "Prompt for the certificate password instead of generating a random one"
            };
            var force = new Option<bool>("--force", "-f")
            {
                Description = "Overwrite the existing certificate and configuration files"
            };
            var skipExisting = new Option<bool>("--skip-existing", "-s")
            {
                Description = "Keep the configuration files that already exist, so the command can run on every container start"
            };
            var trackGeneratedBackendConfiguration = new Option<bool>("--track-generated-backend-configuration")
            {
                Description = "Create Helm ownership snapshots for newly generated database and caching configuration"
            };

            var create = new Command(
                "create",
                "Generate every configuration file with all default values, the secrets and the data protection certificate")
            {
                dataDirectory, configDirectory, issuer, audience, frontendUrl, emailConfirmation, prompt, force, skipExisting,
                trackGeneratedBackendConfiguration
            };
            create.SetAction(arguments =>
            {
                new StartupSetupRequest(
                    arguments.GetRequiredValue(dataDirectory),
                    arguments.GetRequiredValue(configDirectory),
                    arguments.GetRequiredValue(issuer),
                    arguments.GetRequiredValue(audience),
                    arguments.GetValue(emailConfirmation),
                    ConsolePasswordReader.Resolve(arguments.GetValue(prompt)),
                    arguments.GetValue(force),
                    arguments.GetValue(skipExisting),
                    arguments.GetRequiredValue(frontendUrl)
                )
                {
                    Modules = catalog,
                    TrackGeneratedBackendConfiguration = arguments.GetValue(trackGeneratedBackendConfiguration)
                }.Run(Console.Out);
            });

            root.Add(new Command("startup", "Startup configuration related tools") { create });

            return root;
        }
    }
}
