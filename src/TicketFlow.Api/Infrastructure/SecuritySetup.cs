using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Api.Features.Auth;

namespace TicketFlow.Api.Infrastructure;

public static class SecuritySetup
{
    public const string AntiforgeryHeader = "X-XSRF-TOKEN";

    /// <summary>The default scheme: it picks the access token or the session cookie for each request.</summary>
    public const string SessionOrAccessTokenScheme = "SessionOrAccessToken";

    public static IServiceCollection AddIdentityAndSession(
        this IServiceCollection services,
        IHostEnvironment environment,
        IConfiguration configuration)
    {
        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;

                // The user name is the email, which is validated separately; Identity's default character
                // list would reject valid addresses such as o'brien@example.com.
                options.User.AllowedUserNameCharacters = string.Empty;

                // Length matters more than composition rules.
                options.Password.RequiredLength = PasswordRules.MinimumLength;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;

                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager();

        // One identity per request (AD-02, R-001-3): the access token when the request has an Authorization
        // header, and the session cookie otherwise. Authenticating both would merge two identities into
        // one principal, and a role check could pass through either of them.
        services.AddAuthentication(SessionOrAccessTokenScheme)
            .AddPolicyScheme(SessionOrAccessTokenScheme, displayName: null, options =>
                options.ForwardDefaultSelector = context =>
                    context.Request.Headers.Authorization.Count > 0
                        ? AccessTokenAuthenticationHandler.SchemeName
                        : IdentityConstants.ApplicationScheme)
            .AddScheme<AuthenticationSchemeOptions, AccessTokenAuthenticationHandler>(
                AccessTokenAuthenticationHandler.SchemeName, configureOptions: null)
            .AddIdentityCookies();
        services.AddAuthorization();

        // Local HTTP is allowed only for development and tests. Everywhere else cookies require HTTPS
        // and use the __Host- prefix, which browsers only accept on secure, host-only cookies.
        // Session:AllowInsecureCookies exists for running the container image on http://localhost. It
        // must stay off wherever the application is reachable over a network.
        var isLocal = environment.IsDevelopment()
            || environment.IsEnvironment("Testing")
            || configuration.GetValue<bool>("Session:AllowInsecureCookies");
        var securePolicy = isLocal ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        var prefix = isLocal ? string.Empty : "__Host-";

        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = $"{prefix}TicketFlow.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = securePolicy;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = true;
        });

        // How often a session is checked against the user's security stamp.
        services.Configure<SecurityStampValidatorOptions>(
            options => options.ValidationInterval = TimeSpan.FromMinutes(5));

        services.AddAntiforgery(options =>
        {
            options.HeaderName = AntiforgeryHeader;
            options.Cookie.Name = $"{prefix}TicketFlow.Antiforgery";
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = securePolicy;
        });

        return services;
    }
}
