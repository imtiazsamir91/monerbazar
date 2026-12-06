using ARATDAR.Services;
using Oracle.ManagedDataAccess.Client;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();

// Email OTP সার্ভিস ও SMTP কনফিগারেশন যুক্ত করা হলো
builder.Services.Configure<SmtpSettings>(builder.Configuration.GetSection("SmtpSettings"));
builder.Services.AddScoped<IEmailOtpService, EmailOtpService>();

// Session সার্ভিস যুক্ত করা হলো
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(60);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
});

var app = builder.Build();

app.MapGet("/db-status", (IConfiguration config) =>
{
    var connectionString = config.GetConnectionString("OracleDbContext");
    try
    {
        using var connection = new OracleConnection(connectionString);
        connection.Open();
        return Results.Content($"<h2 style='color:green'>Oracle DB Connected! (Version: {connection.ServerVersion})</h2>", "text/html");
    }
    catch (Exception ex)
    {
        return Results.Content($"<h2 style='color:red'>Connection Failed:</h2><pre>{ex.Message}</pre>", "text/html");
    }
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

// Session মিডলওয়্যার (অবশ্যই UseRouting-এর পরে এবং MapControllerRoute-এর আগে থাকতে হবে)
app.UseSession();

app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();