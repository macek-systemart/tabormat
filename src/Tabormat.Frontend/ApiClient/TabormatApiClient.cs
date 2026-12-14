namespace Tabormat.Frontend.ApiClient;

public partial class TabormatApiClient
{
    static partial void UpdateJsonSerializerSettings(System.Text.Json.JsonSerializerOptions settings)
    {
        settings.PropertyNameCaseInsensitive = true;
    }
}
