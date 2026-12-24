using MaxMind.GeoIP2;
using MaxMind.GeoIP2.Exceptions;
using IP2Region.Net.XDB;
using System.Net;

namespace Aptabase.Features.GeoIP;

public class DatabaseGeoClient : GeoIPClient
{
    private readonly DatabaseReader _db;
    private readonly Searcher _cityDb;

    public DatabaseGeoClient(EnvSettings env)
        : base(env)
    {
        _db = new DatabaseReader(Path.Combine(env.EtcDirectoryPath, "geoip/GeoLite2-Country.mmdb"));
        _cityDb = new Searcher(CachePolicy.Content, Path.Combine(env.EtcDirectoryPath, "geoip/ip2region_v4.xdb"));
    }

    public override GeoLocation GetClientLocation(HttpContext httpContext)
    {
        var ip = httpContext.ResolveClientIpAddress();
        
        if (!IPAddress.TryParse(ip, out var address))
            return GeoLocation.Empty;

        try
        {
            var countryCode = _db.TryCountry(ip, out var country)
                ? country?.Country?.IsoCode?.ToUpper() ?? ""
                : "";
            var city = address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                ? ParseIp2Region(_cityDb.Search(address), countryCode)
                : GeoLocation.Empty;

            return new GeoLocation
            {
                CountryCode = city.CountryCode.Length > 0 ? city.CountryCode : countryCode,
                RegionName = city.RegionName,
                City = city.City
            };
        }
        catch (GeoIP2Exception)
        {
            // A malformed or unsupported address must not reject an analytics event.
            return GeoLocation.Empty;
        }
    }

    private static GeoLocation ParseIp2Region(string? region, string countryCode)
    {
        var fields = region?.Split('|') ?? [];
        if (fields.Length < 3 || string.IsNullOrWhiteSpace(fields[0]) || fields[0] is "0")
            return GeoLocation.Empty;

        return new GeoLocation
        {
            CountryCode = fields.Length > 4 && fields[4].Length == 2 ? fields[4].ToUpper() : countryCode,
            RegionName = fields[1] is "0" ? "" : fields[1],
            City = fields[2] is "0" ? "" : fields[2]
        };
    }
}
