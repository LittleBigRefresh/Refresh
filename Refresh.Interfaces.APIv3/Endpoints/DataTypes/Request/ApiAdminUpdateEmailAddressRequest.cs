namespace Refresh.Interfaces.APIv3.Endpoints.DataTypes.Request;

[JsonObject(NamingStrategyType = typeof(CamelCaseNamingStrategy))]
public class ApiAdminUpdateEmailAddressRequest : ApiAdminRequest
{
    public string EmailAddress { get; set; } = null!;
    public bool? DisallowOldEmailAddress { get; set; }
}