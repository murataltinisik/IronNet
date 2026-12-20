<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Recaptcha

## Registration

- `void AddIronNetRecaptcha(this IServiceCollection services, IConfiguration configuration)`: Registers `RecaptchaService` along with its configuration and the HttpClient it uses to call Google's siteverify API.
- `void AddIronNetTurnstile(this IServiceCollection services, IConfiguration configuration)`: Cloudflare Turnstile as the IRecaptchaService behind [RequireRecaptcha].
- `void AddIronNetHCaptcha(this IServiceCollection services, IConfiguration configuration)`: hCaptcha as the IRecaptchaService behind [RequireRecaptcha].
