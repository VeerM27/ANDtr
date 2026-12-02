using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// SQLite so nobody has to install a database server to run this
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlite(connectionString));
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

// Identity with roles, so [Authorize(Roles = ...)] works
builder.Services.AddDefaultIdentity<ApplicationUser>(options => options.SignIn.RequireConfirmedAccount = true)
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager<ActiveUserSignInManager>();

// check the user on every request, so a deactivated user is out on their next click
builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);
builder.Services.AddScoped<NoticeImporter>();
builder.Services.AddScoped<NoticeRefresher>();
builder.Services.AddScoped<NoticeSearchService>();
builder.Services.AddScoped<RiskReviewService>();
builder.Services.AddScoped<SharedReviewService>();
builder.Services.AddScoped<UserDeactivator>();
builder.Services.AddScoped<UserListReader>();
builder.Services.AddScoped<ActivityLogger>();
builder.Services.AddScoped<ActivityLogReader>();
builder.Services.AddSingleton<DatasetUploadStore>();
builder.Services.AddScoped<DevDataSeeder>();
builder.Services.AddControllersWithViews();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();

    // only seed in development, markers run it locally and need data on the first run
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<DevDataSeeder>().SeedAsync();
}
else
{
    // friendly error page instead of a stack trace
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();

// who you are first, then what you're allowed to see
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

// admin pages live in the Admin area, so that route has to come first
app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

// Identity's login and register pages are Razor Pages
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
