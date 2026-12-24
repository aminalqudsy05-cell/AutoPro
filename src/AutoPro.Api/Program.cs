using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using AutoPro.Infrastructure.Identity;
using AutoPro.Domain.Inventory;
using AutoPro.Domain.Common;
using AutoPro.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

var defaultCulture = CultureInfo.GetCultureInfo("ar-YE");
CultureInfo.DefaultThreadCurrentCulture = defaultCulture;
CultureInfo.DefaultThreadCurrentUICulture = defaultCulture;

var connectionString = builder.Configuration.GetConnectionString("AutoPro")
    ?? throw new InvalidOperationException("Connection string 'AutoPro' is not configured.");
var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
{
    throw new InvalidOperationException(
        "Configure Jwt:Key with a secret of at least 32 bytes using user-secrets or the JWT__KEY environment variable.");
}

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<AutoProDbContext>(options => options.UseSqlServer(connectionString));

builder.Services
    .AddIdentityCore<ApplicationUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 10;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.SignIn.RequireConfirmedEmail = false;
    })
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<AutoProDbContext>()
    .AddSignInManager();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "AutoPro",
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"] ?? "AutoPro.Desktop",
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = ClaimTypes.Name,
            RoleClaimType = ClaimTypes.Role
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("InventoryWrite", policy => policy.RequireRole("Admin", "Manager"));
});

var app = builder.Build();


await using (var startupScope = app.Services.CreateAsyncScope())
{
    var db = startupScope.ServiceProvider.GetRequiredService<AutoProDbContext>();
    if (builder.Configuration.GetValue("Database:ApplyMigrationsOnStartup", true))
        await db.Database.MigrateAsync();

    var roleManager = startupScope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
    foreach (var roleName in new[] { "Admin", "Manager", "User" })
    {
        if (!await roleManager.RoleExistsAsync(roleName))
        {
            var roleResult = await roleManager.CreateAsync(new IdentityRole<Guid>(roleName));
            if (!roleResult.Succeeded)
                throw new InvalidOperationException($"Unable to initialize role '{roleName}'.");
        }
    }

    var bootstrapEmail = Environment.GetEnvironmentVariable("BOOTSTRAP_ADMIN_EMAIL")
        ?? builder.Configuration["BootstrapAdmin:Email"];
    var bootstrapPassword = Environment.GetEnvironmentVariable("BOOTSTRAP_ADMIN_PASSWORD")
        ?? builder.Configuration["BootstrapAdmin:Password"];

    if (string.IsNullOrWhiteSpace(bootstrapEmail) != string.IsNullOrWhiteSpace(bootstrapPassword))
        throw new InvalidOperationException("Both BOOTSTRAP_ADMIN_EMAIL and BOOTSTRAP_ADMIN_PASSWORD must be configured together.");

    if (!string.IsNullOrWhiteSpace(bootstrapEmail) && !string.IsNullOrWhiteSpace(bootstrapPassword))
    {
        var userManager = startupScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await userManager.FindByEmailAsync(bootstrapEmail.Trim());
        if (admin is null)
        {
            admin = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = bootstrapEmail.Trim(),
                Email = bootstrapEmail.Trim(),
                DisplayName = "مدير النظام",
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow,
                EmailConfirmed = true
            };
            var createResult = await userManager.CreateAsync(admin, bootstrapPassword);
            if (!createResult.Succeeded)
                throw new InvalidOperationException("Bootstrap administrator creation failed: " +
                    string.Join("; ", createResult.Errors.Select(error => error.Description)));
        }
        else if (!await userManager.CheckPasswordAsync(admin, bootstrapPassword))
        {
            throw new InvalidOperationException("The configured bootstrap password does not match the existing account.");
        }

        if (!await userManager.IsInRoleAsync(admin, "Admin"))
        {
            var roleResult = await userManager.AddToRoleAsync(admin, "Admin");
            if (!roleResult.Succeeded)
                throw new InvalidOperationException("Unable to assign the Admin role to the bootstrap account.");
        }
    }
}

app.UseExceptionHandler();
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthChecks("/health");
app.MapGet("/", () => Results.Ok(new
{
    application = "AUTO PRO",
    status = "running",
    culture = "ar-YE",
    currency = "YER"
}));

var auth = app.MapGroup("/api/auth").WithTags("Authentication");

auth.MapPost("/register", async (
    RegisterRequest request,
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager) =>
{
    if (string.IsNullOrWhiteSpace(request.Email) ||
        string.IsNullOrWhiteSpace(request.DisplayName) ||
        string.IsNullOrWhiteSpace(request.Password))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["request"] = ["الاسم والبريد الإلكتروني وكلمة المرور حقول مطلوبة."]
        });
    }

    var email = request.Email.Trim();
    var existing = await userManager.FindByEmailAsync(email);
    if (existing is not null)
        return Results.Conflict(new { message = "البريد الإلكتروني مسجل مسبقاً." });

    var user = new ApplicationUser
    {
        Id = Guid.NewGuid(),
        UserName = email,
        Email = email,
        DisplayName = request.DisplayName.Trim(),
        IsActive = true,
        CreatedAtUtc = DateTime.UtcNow
    };

    var result = await userManager.CreateAsync(user, request.Password);
    if (!result.Succeeded)
        return Results.ValidationProblem(result.Errors
            .GroupBy(error => error.Code)
            .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray()));

    const string defaultRole = "User";
    if (!await roleManager.RoleExistsAsync(defaultRole))
    {
        var roleResult = await roleManager.CreateAsync(new IdentityRole<Guid>(defaultRole));
        if (!roleResult.Succeeded)
        {
            await userManager.DeleteAsync(user);
            return Results.Problem("تعذر إعداد دور المستخدم الافتراضي.");
        }
    }

    var roleAssignment = await userManager.AddToRoleAsync(user, defaultRole);
    if (!roleAssignment.Succeeded)
    {
        await userManager.DeleteAsync(user);
        return Results.Problem("تعذر إسناد دور المستخدم الافتراضي.");
    }

    return Results.Created($"/api/users/{user.Id}", new
    {
        user.Id,
        user.Email,
        user.DisplayName,
        role = defaultRole
    });
})
.AllowAnonymous();

auth.MapPost("/login", async (
    LoginRequest request,
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IConfiguration configuration) =>
{
    if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        return Results.BadRequest(new { message = "البريد الإلكتروني وكلمة المرور مطلوبان." });

    var user = await userManager.FindByEmailAsync(request.Email.Trim());
    if (user is null || !user.IsActive)
        return Results.Unauthorized();

    var signIn = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
    if (!signIn.Succeeded)
        return Results.Unauthorized();

    var roles = await userManager.GetRolesAsync(user);
    var claims = new List<Claim>
    {
        new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
        new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
        new(ClaimTypes.Name, user.DisplayName),
        new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
    };
    claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));

    var issuer = configuration["Jwt:Issuer"] ?? "AutoPro";
    var audience = configuration["Jwt:Audience"] ?? "AutoPro.Desktop";
    var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(configuration["Jwt:Key"]!));
    var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
    var expiresAt = DateTime.UtcNow.AddMinutes(30);
    var token = new JwtSecurityToken(issuer, audience, claims, DateTime.UtcNow, expiresAt, credentials);

    return Results.Ok(new
    {
        accessToken = new JwtSecurityTokenHandler().WriteToken(token),
        tokenType = "Bearer",
        expiresAtUtc = expiresAt,
        user = new { user.Id, user.Email, user.DisplayName, roles }
    });
})
.AllowAnonymous();

app.MapGet("/api/account/me", (ClaimsPrincipal principal) =>
    Results.Ok(new
    {
        id = principal.FindFirstValue(JwtRegisteredClaimNames.Sub),
        name = principal.Identity?.Name,
        email = principal.FindFirstValue(JwtRegisteredClaimNames.Email),
        roles = principal.FindAll(ClaimTypes.Role).Select(claim => claim.Value)
    }))
    .RequireAuthorization();


var imageStorageRoot = builder.Configuration["VehicleImages:StoragePath"]
    ?? Path.Combine(app.Environment.ContentRootPath, "App_Data", "vehicle-images");
var vehicles = app.MapGroup("/api/vehicles").WithTags("Vehicle inventory").RequireAuthorization();

vehicles.MapGet("/", async (
    AutoProDbContext db,
    string? search,
    VehicleStatus? status,
    int page = 1,
    int pageSize = 25,
    CancellationToken cancellationToken = default) =>
{
    page = Math.Max(1, page);
    pageSize = Math.Clamp(pageSize, 1, 100);
    var query = db.Vehicles.AsNoTracking().AsQueryable();
    if (!string.IsNullOrWhiteSpace(search))
    {
        var term = search.Trim();
        query = query.Where(x => x.Make.Contains(term) || x.Model.Contains(term) ||
            (x.Vin != null && x.Vin.Contains(term)) ||
            (x.PlateNumber != null && x.PlateNumber.Contains(term)));
    }
    if (status.HasValue) query = query.Where(x => x.Status == status.Value);

    var totalCount = await query.CountAsync(cancellationToken);
    var items = await query.OrderByDescending(x => x.CreatedAtUtc)
        .Skip((page - 1) * pageSize).Take(pageSize)
        .Select(x => new VehicleResponse(x.Id, x.Make, x.Model, x.ModelYear, x.Vin,
            x.PlateNumber, x.Color, x.MileageKm, x.Condition, x.Status,
            x.PurchasePrice, x.AskingPrice, x.Notes, x.CreatedAtUtc, x.UpdatedAtUtc))
        .ToListAsync(cancellationToken);
    return Results.Ok(new { items, page, pageSize, totalCount });
});

vehicles.MapGet("/{id:guid}", async (Guid id, AutoProDbContext db, CancellationToken cancellationToken) =>
{
    var x = await db.Vehicles.AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
    return x is null ? Results.NotFound() : Results.Ok(ToVehicleResponse(x));
});

vehicles.MapPost("/", async (
    VehicleWriteRequest request,
    AutoProDbContext db,
    ClaimsPrincipal principal,
    CancellationToken cancellationToken) =>
{
    if (!Enum.IsDefined(request.Condition))
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["condition"] = ["حالة السيارة غير صحيحة."] });

    var vin = string.IsNullOrWhiteSpace(request.Vin) ? null : request.Vin.Trim().ToUpperInvariant();
    if (vin is not null && await db.Vehicles.AnyAsync(x => x.Vin == vin, cancellationToken))
        return Results.Conflict(new { message = "رقم الهيكل مسجل لسيارة أخرى." });

    try
    {
        var vehicle = new Vehicle(request.Make, request.Model, request.ModelYear, request.Condition,
            request.PurchasePrice, request.AskingPrice, vin, request.PlateNumber,
            request.Color, request.MileageKm, request.Notes);
        db.Vehicles.Add(vehicle);
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown",
            "Create", "Vehicle", vehicle.Id.ToString(), $"VIN: {vehicle.Vin ?? "N/A"}"));
        await db.SaveChangesAsync(cancellationToken);
        return Results.Created($"/api/vehicles/{vehicle.Id}", ToVehicleResponse(vehicle));
    }
    catch (ArgumentException ex)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["vehicle"] = [ex.Message] });
    }
    catch (DbUpdateException)
    {
        return Results.Conflict(new { message = "تعذر حفظ السيارة؛ تحقق من عدم تكرار رقم الهيكل." });
    }
}).RequireAuthorization("InventoryWrite").WithName("CreateVehicle");

vehicles.MapPut("/{id:guid}", async (
    Guid id,
    VehicleWriteRequest request,
    AutoProDbContext db,
    ClaimsPrincipal principal,
    CancellationToken cancellationToken) =>
{
    var vehicle = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    if (vehicle is null) return Results.NotFound();
    var vin = string.IsNullOrWhiteSpace(request.Vin) ? null : request.Vin.Trim().ToUpperInvariant();
    if (vin is not null && await db.Vehicles.AnyAsync(x => x.Id != id && x.Vin == vin, cancellationToken))
        return Results.Conflict(new { message = "رقم الهيكل مسجل لسيارة أخرى." });

    try
    {
        vehicle.UpdateDetails(request.Make, request.Model, request.ModelYear, request.Condition,
            request.PurchasePrice, request.AskingPrice, vin, request.PlateNumber,
            request.Color, request.MileageKm, request.Notes);
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown",
            "Update", "Vehicle", vehicle.Id.ToString()));
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToVehicleResponse(vehicle));
    }
    catch (ArgumentException ex)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["vehicle"] = [ex.Message] });
    }
    catch (DbUpdateException)
    {
        return Results.Conflict(new { message = "تعذر تحديث السيارة؛ تحقق من عدم تكرار رقم الهيكل." });
    }
}).RequireAuthorization("InventoryWrite");

vehicles.MapPatch("/{id:guid}/status", async (
    Guid id,
    VehicleStatusRequest request,
    AutoProDbContext db,
    ClaimsPrincipal principal,
    CancellationToken cancellationToken) =>
{
    var vehicle = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    if (vehicle is null) return Results.NotFound();
    try
    {
        vehicle.ChangeStatus(request.Status);
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown",
            "ChangeStatus", "Vehicle", vehicle.Id.ToString(), request.Status.ToString()));
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToVehicleResponse(vehicle));
    }
    catch (ArgumentOutOfRangeException)
    {
        return Results.BadRequest(new { message = "حالة السيارة غير صحيحة." });
    }
}).RequireAuthorization("InventoryWrite");


vehicles.MapGet("/{id:guid}/images", async (
    Guid id,
    AutoProDbContext db,
    CancellationToken cancellationToken) =>
{
    if (!await db.Vehicles.AnyAsync(x => x.Id == id, cancellationToken))
        return Results.NotFound();

    var images = await db.VehicleImages.AsNoTracking()
        .Where(x => x.VehicleId == id)
        .OrderByDescending(x => x.CreatedAtUtc)
        .Select(x => new VehicleImageResponse(x.Id, x.FileName, x.ContentType, x.SizeBytes, x.CreatedAtUtc))
        .ToListAsync(cancellationToken);
    return Results.Ok(images);
});

vehicles.MapGet("/{id:guid}/images/{imageId:guid}", async (
    Guid id,
    Guid imageId,
    AutoProDbContext db) =>
{
    var image = await db.VehicleImages.AsNoTracking()
        .FirstOrDefaultAsync(x => x.Id == imageId && x.VehicleId == id);
    if (image is null) return Results.NotFound();

    var path = Path.Combine(imageStorageRoot, image.StorageKey);
    if (!File.Exists(path)) return Results.NotFound();
    return Results.File(path, image.ContentType, enableRangeProcessing: true);
});

vehicles.MapPost("/{id:guid}/images", async (
    Guid id,
    IFormFile file,
    AutoProDbContext db,
    ClaimsPrincipal principal,
    CancellationToken cancellationToken) =>
{
    if (file is null || file.Length <= 0 || file.Length > 10 * 1024 * 1024)
        return Results.BadRequest(new { message = "حجم الصورة يجب أن يكون بين 1 بايت و10 ميجابايت." });

    var extension = file.ContentType switch
    {
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        "image/webp" => ".webp",
        _ => null
    };
    if (extension is null)
        return Results.BadRequest(new { message = "الصيغ المدعومة هي JPEG وPNG وWebP فقط." });

    var vehicle = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    if (vehicle is null) return Results.NotFound();

    await using var input = file.OpenReadStream();
    var header = new byte[12];
    var headerLength = await input.ReadAsync(header.AsMemory(0, header.Length), cancellationToken);
    if (!IsSupportedImageSignature(header, headerLength, file.ContentType))
        return Results.BadRequest(new { message = "محتوى الملف لا يطابق نوع الصورة المعلن." });

    input.Position = 0;
    Directory.CreateDirectory(imageStorageRoot);
    var storageKey = $"{Guid.NewGuid():N}{extension}";
    var fullPath = Path.Combine(imageStorageRoot, storageKey);

    try
    {
        await using (var output = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await input.CopyToAsync(output, cancellationToken);

        var image = new VehicleImage(vehicle.Id, file.FileName, file.ContentType, storageKey, file.Length);
        db.VehicleImages.Add(image);
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown",
            "UploadImage", "Vehicle", vehicle.Id.ToString(), storageKey));
        await db.SaveChangesAsync(cancellationToken);

        return Results.Created($"/api/vehicles/{id}/images/{image.Id}",
            new VehicleImageResponse(image.Id, image.FileName, image.ContentType, image.SizeBytes, image.CreatedAtUtc));
    }
    catch
    {
        if (File.Exists(fullPath)) File.Delete(fullPath);
        throw;
    }
})
.DisableAntiforgery()
.WithMetadata(new RequestSizeLimitAttribute(11 * 1024 * 1024))
.RequireAuthorization("InventoryWrite");

vehicles.MapDelete("/{id:guid}/images/{imageId:guid}", async (
    Guid id,
    Guid imageId,
    AutoProDbContext db,
    ClaimsPrincipal principal,
    CancellationToken cancellationToken) =>
{
    var image = await db.VehicleImages.FirstOrDefaultAsync(x => x.Id == imageId && x.VehicleId == id, cancellationToken);
    if (image is null) return Results.NotFound();

    var storageKey = image.StorageKey;
    db.VehicleImages.Remove(image);
    db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown",
        "DeleteImage", "Vehicle", id.ToString(), storageKey));
    await db.SaveChangesAsync(cancellationToken);

    var path = Path.Combine(imageStorageRoot, storageKey);
    if (File.Exists(path)) File.Delete(path);
    return Results.NoContent();
})
.RequireAuthorization("InventoryWrite");

static bool IsSupportedImageSignature(byte[] header, int length, string contentType)
{
    if (contentType == "image/jpeg")
        return length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
    if (contentType == "image/png")
        return length >= 8 && header.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
    if (contentType == "image/webp")
        return length >= 12 && header.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
               header.AsSpan(8, 4).SequenceEqual("WEBP"u8);
    return false;
}

static VehicleResponse ToVehicleResponse(Vehicle x) =>
    new(x.Id, x.Make, x.Model, x.ModelYear, x.Vin, x.PlateNumber, x.Color,
        x.MileageKm, x.Condition, x.Status, x.PurchasePrice, x.AskingPrice,
        x.Notes, x.CreatedAtUtc, x.UpdatedAtUtc);

app.Run();

public sealed record RegisterRequest(string DisplayName, string Email, string Password);
public sealed record LoginRequest(string Email, string Password);
public partial class Program;

public sealed record VehicleWriteRequest(
    string Make,
    string Model,
    int ModelYear,
    VehicleCondition Condition,
    decimal PurchasePrice,
    decimal AskingPrice,
    string? Vin,
    string? PlateNumber,
    string? Color,
    int MileageKm,
    string? Notes);

public sealed record VehicleStatusRequest(VehicleStatus Status);

public sealed record VehicleResponse(
    Guid Id,
    string Make,
    string Model,
    int ModelYear,
    string? Vin,
    string? PlateNumber,
    string? Color,
    int MileageKm,
    VehicleCondition Condition,
    VehicleStatus Status,
    decimal PurchasePrice,
    decimal AskingPrice,
    string? Notes,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record VehicleImageResponse(Guid Id, string FileName, string ContentType, long SizeBytes, DateTime CreatedAtUtc);
