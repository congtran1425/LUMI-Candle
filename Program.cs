using LUMI_Candle.Controllers;
using LUMI_Candle.Models;
using LUMI_Candle.Data;
using LUMI_Candle.Services;
using LUMI_Candle.Models.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
var adminAccess = new AdminAccessOptions(
    RequireAuthentication: !builder.Environment.IsDevelopment() ||
                           builder.Configuration.GetValue("Admin:RequireAuthentication", true));

// Add services to the container.
builder.Services.AddControllersWithViews();
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");
builder.Services.AddDbContext<ApplicationDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddIdentity<CustomerUser, IdentityRole>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.SignIn.RequireConfirmedAccount = false;
        options.Password.RequireNonAlphanumeric = false;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();
builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
    options.TokenLifespan = TimeSpan.FromHours(1));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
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
builder.Services.AddScoped<ICatalogService, CatalogService>();
builder.Services.AddScoped<ICustomerCatalogService, CustomerCatalogService>();
builder.Services.AddScoped<IAdminOrderQueryService, AdminOrderQueryService>();
builder.Services.AddScoped<CustomerCommunicationStore>();
builder.Services.AddScoped<AdminDashboardQueryService>();
builder.Services.AddScoped<IPasswordResetEmailSender, SmtpPasswordResetEmailSender>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(adminAccess);
builder.Services.AddAuthentication()
    .AddCookie(AdminController.AuthenticationScheme, options =>
    {
        options.LoginPath = "/Admin/Login";
    });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(CustomerAccountDefaults.Policy, policy =>
    {
        policy.AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
              .RequireAuthenticatedUser()
              .RequireRole(CustomerAccountDefaults.Role);
    })
    .AddPolicy(AdminController.AccessPolicy, policy =>
    {
        if (adminAccess.RequireAuthentication)
        {
            policy.AddAuthenticationSchemes(AdminController.AuthenticationScheme)
                  .RequireAuthenticatedUser();
        }
        else
        {
            policy.RequireAssertion(_ => true);
        }
    });

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Home/SignIn";
    options.AccessDeniedPath = "/Home/SignIn";
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

public partial class Program { }
