using LUMI_Candle.Controllers;
using LUMI_Candle.Models;
using LUMI_Candle.Data;
using LUMI_Candle.Services;
using LUMI_Candle.Models.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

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
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddSingleton(sp =>
{
    var location = sp.GetRequiredService<IConfiguration>()["ProductImages:Directory"] ?? "App_Data/product-images";
    var directory = Path.GetFullPath(location, sp.GetRequiredService<IWebHostEnvironment>().ContentRootPath);
    return new ProductImageStore(directory, sp.GetRequiredService<ILogger<ProductImageStore>>());
});
builder.Services.AddScoped<ICatalogService, CatalogService>();
builder.Services.AddScoped<ICustomerCatalogService, CustomerCatalogService>();
builder.Services.AddScoped<IAdminOrderQueryService, AdminOrderQueryService>();
builder.Services.AddScoped<CustomerCommunicationStore>();
builder.Services.AddScoped<AdminDashboardQueryService>();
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

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapGet("/media/products/{key:guid}.webp", (Guid key, ProductImageStore images) => images.Open(key));

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

public partial class Program { }
