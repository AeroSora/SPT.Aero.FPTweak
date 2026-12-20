// Display hint object passed as a ConfigDescription tag. ConfigurationManager
// reads it by type name and field name, so only the fields this plugin sets
// are declared here.
internal sealed class ConfigurationManagerAttributes
{
    // Position of the setting within its section.
    public int? Order;

    // When true the setting is hidden unless advanced settings are shown.
    public bool? IsAdvanced;
}
