using MaxMind.GeoIP2;
using MaxMind.GeoIP2.Exceptions;
using System.Net;

namespace Aptabase.Features.GeoIP;

public class DatabaseGeoClient : GeoIPClient
{
    private readonly DatabaseReader _db;

    public DatabaseGeoClient(EnvSettings env)
        : base(env)
    {
        _db = new DatabaseReader(Path.Combine(env.EtcDirectoryPath, "geoip/GeoLite2-City.mmdb"));
    }

    public override GeoLocation GetClientLocation(HttpContext httpContext)
    {
        var ip = httpContext.ResolveClientIpAddress();
        
        if (!IPAddress.TryParse(ip, out _))
            return GeoLocation.Empty;

        try
        {
            return _db.TryCity(ip, out var city) ? new GeoLocation
            {
                CountryCode = city?.Country?.IsoCode?.ToUpper() ?? "",
                RegionName = city?.MostSpecificSubdivision.Name ?? ""
            } : GeoLocation.Empty;
        }
        catch (GeoIP2Exception)
        {
            // A malformed or unsupported address must not reject an analytics event.
            return GeoLocation.Empty;
        }
    }
}
