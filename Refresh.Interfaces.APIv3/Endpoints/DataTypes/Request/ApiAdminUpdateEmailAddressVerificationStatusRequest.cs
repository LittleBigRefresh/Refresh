namespace Refresh.Interfaces.APIv3.Endpoints.DataTypes.Request;

[JsonObject(NamingStrategyType = typeof(CamelCaseNamingStrategy))]
public class ApiAdminUpdateEmailAddressVerificationStatusRequest : ApiAdminRequest
{
    public bool NewVerificationStatus { get; set; }
}