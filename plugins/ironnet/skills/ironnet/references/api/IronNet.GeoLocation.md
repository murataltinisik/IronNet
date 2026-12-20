<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.GeoLocation

## Registration

- `void AddIronNetGeoLocation(this IServiceCollection services)`: Registers IGeoLocationService with default options (free ip-api.com endpoint).
- `void AddIronNetGeoLocation(this IServiceCollection services, IConfiguration configuration)`: Same, with options from "IronNet:Services:GeoLocation" (e.g. a Pro ApiKey for HTTPS).
