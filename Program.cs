using LUMI_Candle.Controllers;
using LUMI_Candle.Models;
using LUMI_Candle.Data;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Blog;
using LUMI_Candle.Services.Catalog;
using System.Security.Claims;
using LUMI_Candle.Models.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Threading.RateLimiting;
using LUMI_Candle.Services.Checkout;
using LUMI_Candle.Services.Vouchers;
using LUMI_Candle.Services.Customers;
using LUMI_Candle.Services.Promotions;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
var tunnelHost = builder.Configuration["Tunnel:Hostname"];
if (!string.IsNullOrWhiteSpace(tunnelHost))
{
    if (!IPAddress.TryParse(builder.Configuration["Tunnel:Gateway"], out var gateway))
        throw new InvalidOperationException("Tunnel:Gateway must be the Docker bridge gateway address.");

    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.KnownProxies.Add(gateway);
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardedForHeaderName = "CF-Connecting-IP";
        options.ForwardLimit = 1;
    });
    builder.Services.AddHttpsRedirection(options => options.HttpsPort = 443);
}

var adminAccess = new AdminAccessOptions(
    RequireAuthentication: !builder.Environment.IsDevelopment() ||
                           builder.Configuration.GetValue("Admin:RequireAuthentication", true));

// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services.AddMemoryCache();
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");
builder.Services.AddDbContext<ApplicationDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddIdentity<CustomerUser, IdentityRole>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.SignIn.RequireConfirmedAccount = false;
        options.Password.RequireNonAlphanumeric = false;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
    options.ValidationInterval = TimeSpan.FromMinutes(1));
builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
    options.TokenLifespan = TimeSpan.FromHours(1));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = (context, cancellationToken) =>
    {
        var policy = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        if (policy is not ("review-submit" or "blog-write" or "blog-reaction" or "contact-submit" or "newsletter-submit"))
            return ValueTask.CompletedTask;

        context.HttpContext.Response.ContentType = "text/plain; charset=utf-8";
        return new ValueTask(context.HttpContext.Response.WriteAsync(
            "Bạn thao tác hơi nhanh, thử lại sau ít phút nhé.", cancellationToken));
    };
    options.AddPolicy("contact-submit", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(5), QueueLimit = 0 }));
    options.AddPolicy("newsletter-submit", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(5), QueueLimit = 0 }));
    options.AddPolicy("review-submit", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(10), QueueLimit = 0 }));
    options.AddPolicy("blog-reaction", context => RateLimitPartition.GetFixedWindowLimiter(
        BlogAudienceService.VisitorKey(context, context.User.FindFirstValue(ClaimTypes.NameIdentifier)),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("voucher", context =>
    {
        var userId = context.User.IsInRole(CustomerAccountDefaults.Role)
            ? context.User.FindFirstValue(ClaimTypes.NameIdentifier) : null;
        var key = userId is null
            ? $"guest:{context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown"}"
            : $"customer:{userId}";
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = userId is null ? 10 : 20,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
    options.AddPolicy("wishlist", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("customer-checkout", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("blog-write", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("password-reset-request", context =>
    {
        var remoteAddress = context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(remoteAddress, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(15),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
});
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<VoucherService>();
builder.Services.AddScoped<AdminVoucherService>();
builder.Services.AddScoped<IPricingService, PricingService>();
builder.Services.AddScoped<AdminPromotionService>();
builder.Services.AddScoped<PromotionShowcase>();
builder.Services.AddSingleton<DeliveryCatalog>();
builder.Services.AddSingleton<CheckoutPaymentAccess>();
builder.Services.Configure<ZaloPayOptions>(builder.Configuration.GetSection("ZaloPay"));
builder.Services.AddHttpClient<ZaloPayGateway>(client =>
{
    client.BaseAddress = new Uri("https://sb-openapi.zalopay.vn/");
    client.Timeout = TimeSpan.FromSeconds(8);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<ZaloPayCheckout>();
builder.Services.AddHostedService<ZaloPayReconciliationWorker>();
builder.Services.AddSingleton(sp =>
{
    var location = sp.GetRequiredService<IConfiguration>()["ProductImages:Directory"] ?? "App_Data/product-images";
    var environment = sp.GetRequiredService<IWebHostEnvironment>();
    var directory = Path.GetFullPath(location, environment.ContentRootPath);
    return new ProductImageStore(directory, Path.Combine(environment.WebRootPath, "images", "products", "defaults"));
});
builder.Services.AddScoped<ProductImageLibrary>();
builder.Services.AddSingleton<BlogMediaStorage>();
builder.Services.AddSingleton<BlogPreview>();
builder.Services.AddScoped<BlogArticleService>();
builder.Services.AddScoped<BlogCategoryService>();
builder.Services.AddScoped<BlogCommentModerationService>();
builder.Services.AddScoped<ProductReviewService>();
builder.Services.AddSingleton(services =>
{
    var environment = services.GetRequiredService<IWebHostEnvironment>();
    var configured = builder.Configuration["ReviewImages:Directory"] ?? "App_Data/review-images";
    return new ReviewImageStore(Path.GetFullPath(configured, environment.ContentRootPath));
});
builder.Services.AddScoped<BlogAudienceService>();
builder.Services.AddScoped<ICatalogService, CatalogService>();
builder.Services.AddScoped<CatalogTaxonomyService>();
builder.Services.AddScoped<ICustomerCatalogService, CustomerCatalogService>();
builder.Services.AddScoped<BestSellerService>();
builder.Services.AddScoped<RecommendationService>();
builder.Services.AddScoped<ProductQueryService>();
builder.Services.AddScoped<IAdminOrderQueryService, AdminOrderQueryService>();
builder.Services.AddScoped<CustomerOrderQueryService>();
builder.Services.AddScoped<AdminCustomerService>();
builder.Services.AddScoped<WishlistService>();
builder.Services.AddScoped<CustomerCommunicationStore>();
builder.Services.AddSingleton<CustomerChatLinks>();
builder.Services.AddScoped<AdminDashboardQueryService>();
builder.Services.AddScoped<IPasswordResetEmailSender, SmtpPasswordResetEmailSender>();
builder.Services.AddScoped<AdminAccountProvisioner>();
builder.Services.AddScoped<PublicDemoAccountProvisioner>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(adminAccess);
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(CustomerAccountDefaults.Policy, policy =>
    {
        policy.AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
              .RequireAuthenticatedUser()
              .RequireRole(CustomerAccountDefaults.Role, PublicDemoAccess.CustomerRole);
    })
    .AddPolicy(AdminAccessOptions.Policy, policy =>
    {
        policy.AddAuthenticationSchemes(IdentityConstants.ApplicationScheme);
        policy.RequireAssertion(context => !PublicDemoAccess.IsDemo(context.User));
        if (adminAccess.RequireAuthentication)
        {
            policy.RequireAuthenticatedUser().RequireRole(AdminAccessOptions.Role);
        }
    })
    .AddPolicy(PublicDemoAccess.AnalyticsPolicy, policy =>
        policy.AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
            .RequireAuthenticatedUser().RequireRole(PublicDemoAccess.AdministratorRole));

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Home/SignIn";
    options.AccessDeniedPath = "/Home/SignIn";
    options.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/Admin"))
        {
            var returnUrl = context.Request.PathBase + context.Request.Path + context.Request.QueryString;
            var loginUrl = $"{context.Request.PathBase}/Admin/Login?returnUrl={Uri.EscapeDataString(returnUrl)}";
            context.Response.Redirect(loginUrl);
        }
        else
        {
            context.Response.Redirect(context.RedirectUri);
        }
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        if (context.HttpContext.User.IsInRole(PublicDemoAccess.AdministratorRole) &&
            string.Equals(context.Request.Path.Value?.TrimEnd('/'), "/Admin", StringComparison.OrdinalIgnoreCase))
            context.Response.Redirect(context.Request.PathBase + "/Admin/Demo");
        else if (context.Request.Path.StartsWithSegments("/Admin"))
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
        else
            context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
});

var app = builder.Build();

var seedVouchers = args.Contains(VoucherDemoData.Command, StringComparer.Ordinal);
var seedPromotions = args.Contains(PromotionDemoData.Command, StringComparer.Ordinal);
if (seedVouchers || seedPromotions)
{
    if (!app.Environment.IsDevelopment())
        throw new InvalidOperationException("Commerce demo data can only be created in Development.");

    await using var scope = app.Services.CreateAsyncScope();
    var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
    if (seedVouchers)
        Console.WriteLine($"Created {await VoucherDemoData.SeedAsync(database, clock)} demo vouchers.");
    if (seedPromotions)
    {
        var adminPromotions = scope.ServiceProvider.GetRequiredService<AdminPromotionService>();
        Console.WriteLine($"Created {await PromotionDemoData.SeedAsync(database, adminPromotions, clock)} demo promotions.");
    }
    return;
}

if (args.Contains(AdminAccountProvisioner.ProvisionAdminArgument, StringComparer.Ordinal))
{
    await using var scope = app.Services.CreateAsyncScope();
    var provisioner = scope.ServiceProvider.GetRequiredService<AdminAccountProvisioner>();
    var message = await provisioner.ProvisionAsync(
        builder.Configuration["Admin:Bootstrap:Email"],
        builder.Configuration["Admin:Bootstrap:Password"]);
    Console.WriteLine(message);
    return;
}

if (args.Contains(PublicDemoAccountProvisioner.Command, StringComparer.Ordinal))
{
    var input = await JsonSerializer.DeserializeAsync<Dictionary<string, string>>(Console.OpenStandardInput())
        ?? throw new InvalidOperationException("Pass the demo account passwords as JSON on stdin.");
    await using var scope = app.Services.CreateAsyncScope();
    var provisioner = scope.ServiceProvider.GetRequiredService<PublicDemoAccountProvisioner>();
    await provisioner.ProvisionAsync(input.GetValueOrDefault("administratorPassword"), input.GetValueOrDefault("customerPassword"));
    Console.WriteLine("Public demo accounts are ready.");
    return;
}

// Configure the HTTP request pipeline.
if (!string.IsNullOrWhiteSpace(tunnelHost))
{
    // Only the public hostname goes through cloudflared. Keep the private LAN endpoint local.
    app.UseWhen(context => string.Equals(context.Request.Host.Host, tunnelHost, StringComparison.OrdinalIgnoreCase),
        tunnel =>
        {
            tunnel.UseForwardedHeaders();
            tunnel.UseHttpsRedirection();
        });
}
else
{
    app.UseHttpsRedirection();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseRouting();
app.UseAuthentication();
app.Use(async (context, next) =>
{
    if (PublicDemoAccess.IsDemo(context.User) &&
        (context.Request.Path.StartsWithSegments("/checkout/zalopay") ||
         !(HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method) ||
           context.GetEndpoint()?.Metadata.GetMetadata<AllowPublicDemoPostAttribute>() is not null)))
    {
        await Results.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Tài khoản dùng thử chỉ có quyền xem.",
            detail: "Hãy dùng tài khoản riêng để lưu thay đổi hoặc đặt hàng.").ExecuteAsync(context);
        return;
    }
    await next(context);
});
app.UseRateLimiter();
app.UseAuthorization();

app.MapStaticAssets();
app.MapGet("/uploads/blog/{year:int}/{month:int}/{fileName}",
    (int year, int month, string fileName, BlogMediaStorage images, HttpContext context) => images.Open(year, month, fileName, context));
app.MapGet("/images/products/defaults/{fileName}", (string fileName, ProductImageStore images) => images.OpenBundled(fileName));
app.MapGet("/media/products/{key:guid}.webp", (Guid key, ProductImageStore images) => images.Open(key));
app.MapGet("/media/reviews/{key:guid}.webp", (Guid key, ProductReviewService reviews, CancellationToken token) =>
    reviews.OpenImageAsync(key, token));

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

public partial class Program { }
