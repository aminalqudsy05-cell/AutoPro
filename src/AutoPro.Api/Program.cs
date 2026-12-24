using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using AutoPro.Infrastructure.Identity;
using AutoPro.Domain.Inventory;
using AutoPro.Domain.Common;
using AutoPro.Domain.Commerce;
using AutoPro.Domain.Accounting;
using System.Data;
using System.Threading.RateLimiting;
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
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});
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
    options.AddPolicy("ManagementRead", policy => policy.RequireRole("Admin", "Manager"));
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

    var defaultAccounts = new[]
    {
        new LedgerAccount("1000", "الصندوق", LedgerAccountType.Asset),
        new LedgerAccount("1100", "العملاء / الذمم المدينة", LedgerAccountType.Asset),
        new LedgerAccount("1200", "مخزون السيارات", LedgerAccountType.Asset),
        new LedgerAccount("2000", "الموردون / الذمم الدائنة", LedgerAccountType.Liability),
        new LedgerAccount("2100", "عربون العملاء / التزامات الحجوزات", LedgerAccountType.Liability),
        new LedgerAccount("3000", "رأس المال", LedgerAccountType.Equity),
        new LedgerAccount("4000", "إيرادات المبيعات", LedgerAccountType.Revenue),
        new LedgerAccount("4100", "إيرادات المبالغ المحتفظ بها من المرتجعات", LedgerAccountType.Revenue),
        new LedgerAccount("5000", "تكلفة المبيعات والمصروفات", LedgerAccountType.Expense)
    };
    var existingAccountCodes = await db.LedgerAccounts.Select(x => x.Code).ToListAsync();
    foreach (var account in defaultAccounts.Where(x => !existingAccountCodes.Contains(x.Code)))
        db.LedgerAccounts.Add(account);
    if (defaultAccounts.Any(x => !existingAccountCodes.Contains(x.Code)))
        await db.SaveChangesAsync();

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
if (!app.Environment.IsDevelopment())
    app.UseHsts();
app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();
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
.AllowAnonymous()
.RequireRateLimiting("auth");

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
.AllowAnonymous()
.RequireRateLimiting("auth");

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
    ClaimsPrincipal principal,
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
    var canViewCost = principal.IsInRole("Admin") || principal.IsInRole("Manager");
    var items = await query.OrderByDescending(x => x.CreatedAtUtc)
        .Skip((page - 1) * pageSize).Take(pageSize)
        .Select(x => new VehicleResponse(x.Id, x.Make, x.Model, x.ModelYear, x.Vin,
            x.PlateNumber, x.Color, x.MileageKm, x.Condition, x.Status,
            canViewCost ? x.PurchasePrice : null, x.AskingPrice, x.Notes, x.CreatedAtUtc, x.UpdatedAtUtc))
        .ToListAsync(cancellationToken);
    return Results.Ok(new { items, page, pageSize, totalCount });
});

vehicles.MapGet("/{id:guid}", async (Guid id, AutoProDbContext db, CancellationToken cancellationToken) =>
{
    var x = await db.Vehicles.AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
    return x is null ? Results.NotFound() : Results.Ok(ToVehicleResponse(x));
}).RequireAuthorization("InventoryWrite");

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
        if (vehicle.PurchasePrice > 0)
            await PostAutomaticJournalAsync(db, $"OI-{vehicle.Id:N}", $"إثبات رصيد مخزون افتتاحي للسيارة {vehicle.Make} {vehicle.Model}",
                cancellationToken, ("1200", vehicle.PurchasePrice, 0m, "إثبات تكلفة مخزون افتتاحي"),
                ("3000", 0m, vehicle.PurchasePrice, "مقابل رصيد افتتاحي لحقوق الملكية"));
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
    if (request.PurchasePrice != vehicle.PurchasePrice)
        return Results.Conflict(new { message = "تكلفة الاقتناء لا تُعدّل من شاشة بيانات السيارة حتى لا تختل القيود؛ سجّلها عند الإنشاء أو عبر استلام المشتريات." });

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
    if (request.Status is VehicleStatus.Reserved or VehicleStatus.Sold)
        return Results.Conflict(new { message = "لا يمكن تعيين حالة محجوز أو مباعة يدوياً؛ استخدم عملية الحجز أو البيع." });

    var hasActiveReservation = await db.VehicleReservations.AnyAsync(x =>
        x.VehicleId == id &&
        (x.Status == ReservationStatus.Pending || x.Status == ReservationStatus.Confirmed) &&
        x.ExpiresAtUtc > DateTime.UtcNow, cancellationToken);
    if (hasActiveReservation)
        return Results.Conflict(new { message = "السيارة مرتبطة بحجز نشط؛ استخدم إجراءات الحجز أولاً." });

    var latestConfirmedSaleId = await db.Sales
        .Where(x => x.VehicleId == id && x.Status == SaleStatus.Confirmed)
        .OrderByDescending(x => x.ConfirmedAtUtc)
        .Select(x => (Guid?)x.Id)
        .FirstOrDefaultAsync(cancellationToken);
    if (latestConfirmedSaleId.HasValue)
    {
        var hasApprovedReturn = await db.VehicleReturns.AnyAsync(x =>
            x.SaleId == latestConfirmedSaleId.Value && x.Status == VehicleReturnStatus.Approved,
            cancellationToken);
        if (!hasApprovedReturn || request.Status != VehicleStatus.Available)
            return Results.Conflict(new { message = "السيارة المباعة لا تُعاد إلى المخزون إلا بعد اعتماد إرجاع البيع، ثم إنهاء فحص الصيانة." });
    }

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
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { message = ex.Message });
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
    var headerLength = 0;
    while (headerLength < header.Length)
    {
        var read = await input.ReadAsync(header.AsMemory(headerLength), cancellationToken);
        if (read == 0) break;
        headerLength += read;
    }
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

var commerce = app.MapGroup("/api").WithTags("Sales and purchasing").RequireAuthorization("ManagementRead");

commerce.MapGet("/customers", async (AutoProDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Customers.AsNoTracking().OrderBy(x => x.Name)
        .Select(x => new { x.Id, x.Name, x.Phone, x.Email, x.Address }).ToListAsync(ct)));

commerce.MapPost("/customers", async (CustomerWriteRequest request, AutoProDbContext db, CancellationToken ct) =>
{
    try
    {
        var customer = new Customer(request.Name, request.Phone, request.Email, request.Address);
        db.Customers.Add(customer);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/customers/{customer.Id}", new { customer.Id, customer.Name, customer.Phone, customer.Email, customer.Address });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

commerce.MapGet("/suppliers", async (AutoProDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Suppliers.AsNoTracking().OrderBy(x => x.Name)
        .Select(x => new { x.Id, x.Name, x.Phone, x.Email, x.Address }).ToListAsync(ct)));

commerce.MapPost("/suppliers", async (SupplierWriteRequest request, AutoProDbContext db, CancellationToken ct) =>
{
    try
    {
        var supplier = new Supplier(request.Name, request.Phone, request.Email, request.Address);
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/suppliers/{supplier.Id}", new { supplier.Id, supplier.Name, supplier.Phone, supplier.Email, supplier.Address });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

commerce.MapGet("/suppliers/balances", async (AutoProDbContext db, CancellationToken ct) =>
{
    var rows = await db.Suppliers.AsNoTracking().OrderBy(x => x.Name)
        .Select(s => new
        {
            s.Id, s.Name, s.Phone,
            totalPurchases = db.Purchases.Where(p => p.SupplierId == s.Id && p.Status == PurchaseStatus.Received).Sum(p => (decimal?)p.Amount) ?? 0m,
            totalPaid = db.SupplierPayments.Where(p => p.SupplierId == s.Id).Sum(p => (decimal?)p.Amount) ?? 0m
        }).ToListAsync(ct);
    return Results.Ok(rows.Select(x => new { x.Id, x.Name, x.Phone, x.totalPurchases, x.totalPaid, balance = x.totalPurchases - x.totalPaid }));
});

commerce.MapGet("/suppliers/{id:guid}/payments", async (Guid id, AutoProDbContext db, CancellationToken ct) =>
{
    if (!await db.Suppliers.AnyAsync(x => x.Id == id, ct)) return Results.NotFound();
    var payments = await db.SupplierPayments.AsNoTracking().Where(x => x.SupplierId == id)
        .OrderByDescending(x => x.PaidAtUtc)
        .Select(x => new { x.Id, x.Amount, x.Method, x.Reference, x.PaidAtUtc }).ToListAsync(ct);
    return Results.Ok(payments);
});

commerce.MapPost("/suppliers/{id:guid}/payments", async (
    Guid id, SupplierPaymentWriteRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
    var supplier = await db.Suppliers.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (supplier is null) return Results.NotFound();
    var totalPurchases = await db.Purchases.Where(x => x.SupplierId == id && x.Status == PurchaseStatus.Received)
        .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
    var totalPaid = await db.SupplierPayments.Where(x => x.SupplierId == id)
        .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
    try
    {
        var payment = new SupplierPayment(id, request.Amount, request.Method, request.Reference);
        var balance = decimal.Round(totalPurchases - totalPaid, 2, MidpointRounding.AwayFromZero);
        if (payment.Amount > balance)
            return Results.Conflict(new { message = "مبلغ السداد يتجاوز المستحق المتبقي للمورد.", balance });
        db.SupplierPayments.Add(payment);
        await PostAutomaticJournalAsync(db, $"SP-{payment.Id:N}", $"سداد مستحقات المورد {supplier.Name}", ct,
            ("2000", payment.Amount, 0m, "تخفيض ذمم المورد"),
            ("1000", 0m, payment.Amount, $"سداد بواسطة {payment.Method}"));
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "SupplierPayment", "Supplier", id.ToString(),
            $"Payment {payment.Amount}; method {payment.Method}; reference {payment.Reference}"));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/suppliers/{id}/payments/{payment.Id}",
            new { payment.Id, payment.SupplierId, payment.Amount, payment.Method, payment.Reference, payment.PaidAtUtc,
                balance = balance - payment.Amount });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
    catch (DbUpdateException) { return Results.Conflict(new { message = "تعذر حفظ سداد المورد أو تسجيل القيد المحاسبي." }); }
}).RequireAuthorization("InventoryWrite");

commerce.MapGet("/purchases", async (AutoProDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Purchases.AsNoTracking().OrderByDescending(x => x.CreatedAtUtc)
        .Select(x => new { x.Id, x.SupplierId, x.VehicleId, x.Amount, x.Reference, x.Status, x.CreatedAtUtc, x.ReceivedAtUtc }).ToListAsync(ct)));

commerce.MapPost("/purchases", async (PurchaseWriteRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    if (!await db.Suppliers.AnyAsync(x => x.Id == request.SupplierId, ct))
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["supplier"] = ["المورد غير موجود."] });
    var vehicle = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == request.VehicleId, ct);
    if (vehicle is null)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["vehicle"] = ["السيارة غير موجودة."] });
    if (vehicle.Status != VehicleStatus.Available || vehicle.PurchasePrice > 0 ||
        await db.Purchases.AnyAsync(x => x.VehicleId == request.VehicleId && x.Status == PurchaseStatus.Received, ct))
        return Results.Conflict(new { message = "لا يمكن إنشاء شراء لسيارة غير متاحة أو لها تكلفة اقتناء مسجلة مسبقاً؛ أنشئ السيارة بتكلفة صفر ثم سجّل شراء المورد." });
    try
    {
        var purchase = new Purchase(request.SupplierId, request.VehicleId, request.Amount, request.Reference);
        db.Purchases.Add(purchase);
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Create", "Purchase", purchase.Id.ToString()));
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/purchases/{purchase.Id}", new { purchase.Id, purchase.SupplierId, purchase.VehicleId, purchase.Amount, purchase.Status });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

commerce.MapPost("/purchases/{id:guid}/receive", async (Guid id, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
    var purchase = await db.Purchases.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (purchase is null) return Results.NotFound();
    var vehicle = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == purchase.VehicleId, ct);
    if (vehicle is null) return Results.Conflict(new { message = "السيارة المرتبطة بالمشتريات غير موجودة." });
    if (await db.Purchases.AnyAsync(x => x.Id != id && x.VehicleId == purchase.VehicleId && x.Status == PurchaseStatus.Received, ct))
        return Results.Conflict(new { message = "سبق استلام عملية شراء لهذه السيارة." });
    try
    {
        vehicle.RecordPurchasePrice(purchase.Amount);
        purchase.MarkReceived();
        await PostAutomaticJournalAsync(db, $"AP-{purchase.Id:N}", $"استلام مشتريات السيارة {vehicle.Make} {vehicle.Model}",
            ct, ("1200", purchase.Amount, 0m, "إضافة السيارة إلى المخزون"),
            ("2000", 0m, purchase.Amount, "إثبات مستحقات المورد"));
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Receive", "Purchase", id.ToString(), $"Vehicle {vehicle.Id}; cost {purchase.Amount}"));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { purchase.Id, purchase.Status, purchase.ReceivedAtUtc });
    }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
    catch (DbUpdateException) { return Results.Conflict(new { message = "سبق استلام شراء لهذه السيارة أو تعذر حفظ العملية." }); }
}).RequireAuthorization("InventoryWrite");

commerce.MapPost("/purchases/{id:guid}/cancel", async (Guid id, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    var purchase = await db.Purchases.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (purchase is null) return Results.NotFound();
    try
    {
        purchase.Cancel();
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Cancel", "Purchase", id.ToString()));
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { purchase.Id, purchase.Status });
    }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

commerce.MapGet("/sales", async (AutoProDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Sales.AsNoTracking().OrderByDescending(x => x.CreatedAtUtc)
        .Select(x => new { x.Id, x.CustomerId, x.VehicleId, x.Amount, x.Notes, x.Status, x.CreatedAtUtc, x.ConfirmedAtUtc }).ToListAsync(ct)));

commerce.MapPost("/sales", async (SaleWriteRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    var vehicle = await db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == request.VehicleId, ct);
    if (vehicle is null) return Results.NotFound(new { message = "السيارة غير موجودة." });
    if (vehicle.Status != VehicleStatus.Available) return Results.Conflict(new { message = "السيارة ليست متاحة للبيع." });
    if (request.CustomerId.HasValue && !await db.Customers.AnyAsync(x => x.Id == request.CustomerId.Value, ct))
        return Results.BadRequest(new { message = "العميل غير موجود." });
    try
    {
        var sale = new Sale(request.VehicleId, request.Amount, request.CustomerId, request.Notes);
        db.Sales.Add(sale);
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Create", "Sale", sale.Id.ToString()));
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/sales/{sale.Id}", new { sale.Id, sale.VehicleId, sale.CustomerId, sale.Amount, sale.Status });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

commerce.MapPost("/sales/{id:guid}/confirm", async (Guid id, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
    var sale = await db.Sales.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (sale is null) return Results.NotFound();
    if (sale.Status != SaleStatus.Draft) return Results.Conflict(new { message = "الفاتورة ليست مسودة قابلة للتأكيد." });
    var vehicle = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == sale.VehicleId, ct);
    if (vehicle is null) return Results.Conflict(new { message = "السيارة المرتبطة بالبيع غير موجودة." });
    if (vehicle.Status != VehicleStatus.Available ||
        await db.Sales.AnyAsync(x => x.VehicleId == sale.VehicleId && x.Status == SaleStatus.Confirmed, ct))
        return Results.Conflict(new { message = "تم بيع السيارة أو لم تعد متاحة؛ لا يمكن بيعها مرة أخرى." });

    sale.Confirm();
    vehicle.ChangeStatus(VehicleStatus.Sold);
    var invoice = new Invoice(sale.Id, sale.Amount, $"INV-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid():N}"[..25]);
    db.Invoices.Add(invoice);
    await PostAutomaticJournalAsync(db, $"AS-{sale.Id:N}", $"تأكيد بيع السيارة {vehicle.Make} {vehicle.Model}",
        ct, ("1100", sale.Amount, 0m, "إثبات ذمة العميل"),
        ("4000", 0m, sale.Amount, "إثبات إيراد البيع"));
    if (vehicle.PurchasePrice > 0)
        await PostAutomaticJournalAsync(db, $"AC-{sale.Id:N}", $"إثبات تكلفة السيارة المباعة {vehicle.Make} {vehicle.Model}",
            ct, ("5000", vehicle.PurchasePrice, 0m, "تكلفة السيارة المباعة"),
            ("1200", 0m, vehicle.PurchasePrice, "تخفيض مخزون السيارات"));
    db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Confirm", "Sale", sale.Id.ToString(), invoice.Number));
    await db.SaveChangesAsync(ct);
    await tx.CommitAsync(ct);
    return Results.Ok(new { saleId = sale.Id, saleStatus = sale.Status, invoiceId = invoice.Id, invoice.Number, invoice.TotalAmount, invoiceStatus = invoice.Status });
}).RequireAuthorization("InventoryWrite");

commerce.MapPost("/sales/{id:guid}/cancel", async (Guid id, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    var sale = await db.Sales.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (sale is null) return Results.NotFound();
    try
    {
        sale.Cancel();
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Cancel", "Sale", id.ToString()));
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { sale.Id, sale.Status });
    }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

commerce.MapGet("/invoices", async (AutoProDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Invoices.AsNoTracking().OrderByDescending(x => x.IssuedAtUtc)
        .Select(x => new { x.Id, x.SaleId, x.Number, x.TotalAmount, x.PaidAmount,
            balance = x.Status == InvoiceStatus.Refunded ? 0m : x.TotalAmount - x.PaidAmount, x.Status, x.IssuedAtUtc }).ToListAsync(ct)));

commerce.MapPost("/invoices/{id:guid}/payments", async (Guid id, PaymentWriteRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
    var invoice = await db.Invoices.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (invoice is null) return Results.NotFound();
    try
    {
        invoice.RegisterPayment(request.Amount);
        var installmentPlan = await db.InstallmentPlans.Include(x => x.Installments)
            .FirstOrDefaultAsync(x => x.InvoiceId == invoice.Id, ct);
        if (installmentPlan?.Status == InstallmentPlanStatus.Active)
            installmentPlan.RegisterPayment(request.Amount);
        var payment = new Payment(invoice.Id, request.Amount, request.Method, request.Reference);
        db.Payments.Add(payment);
        await PostAutomaticJournalAsync(db, $"AM-{payment.Id:N}", $"تحصيل دفعة فاتورة {invoice.Number}",
            ct, ("1000", payment.Amount, 0m, $"تحصيل بواسطة {payment.Method}"),
            ("1100", 0m, payment.Amount, "تخفيض ذمم العميل"));
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Payment", "Invoice", invoice.Id.ToString(), $"{payment.Amount} {payment.Method}"));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/invoices/{id}/payments/{payment.Id}",
            new { payment.Id, payment.InvoiceId, payment.Amount, payment.Method, invoice.PaidAmount, balance = invoice.TotalAmount - invoice.PaidAmount, invoice.Status });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

commerce.MapGet("/invoices/{id:guid}/payments", async (Guid id, AutoProDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Payments.AsNoTracking().Where(x => x.InvoiceId == id).OrderBy(x => x.PaidAtUtc)
        .Select(x => new { x.Id, x.Amount, x.Method, x.Reference, x.PaidAtUtc }).ToListAsync(ct)));

var lifecycle = app.MapGroup("/api").WithTags("Reservations, contracts and returns").RequireAuthorization("ManagementRead");

lifecycle.MapGet("/reservations", async (AutoProDbContext db, CancellationToken ct) =>
    Results.Ok(await db.VehicleReservations.AsNoTracking().OrderByDescending(x => x.CreatedAtUtc)
        .Select(x => new { x.Id, x.CustomerId, x.VehicleId, x.ExpiresAtUtc, x.DepositAmount, x.Notes, x.Status, x.CreatedAtUtc, x.ConfirmedAtUtc, x.CompletedAtUtc }).ToListAsync(ct)));

lifecycle.MapPost("/reservations", async (ReservationWriteRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
    if (!await db.Customers.AnyAsync(x => x.Id == request.CustomerId, ct))
        return Results.BadRequest(new { message = "العميل غير موجود." });
    var vehicle = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == request.VehicleId, ct);
    if (vehicle is null) return Results.NotFound(new { message = "السيارة غير موجودة." });
    if (vehicle.Status != VehicleStatus.Available ||
        await db.VehicleReservations.AnyAsync(x => x.VehicleId == request.VehicleId &&
            (x.Status == ReservationStatus.Pending || x.Status == ReservationStatus.Confirmed) &&
            x.ExpiresAtUtc > DateTime.UtcNow, ct))
        return Results.Conflict(new { message = "السيارة غير متاحة للحجز." });
    try
    {
        var reservation = new VehicleReservation(request.CustomerId, request.VehicleId, request.ExpiresAtUtc, request.DepositAmount, request.Notes);
        vehicle.ChangeStatus(VehicleStatus.Reserved);
        db.VehicleReservations.Add(reservation);
        if (reservation.DepositAmount > 0)
            await PostAutomaticJournalAsync(db, $"RD-{reservation.Id:N}", $"استلام عربون الحجز {reservation.Id}",
                ct, ("1000", reservation.DepositAmount, 0m, "استلام عربون قابل للاسترداد"),
                ("2100", 0m, reservation.DepositAmount, "إثبات التزام عربون العميل"));
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Create", "VehicleReservation", reservation.Id.ToString()));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/reservations/{reservation.Id}", new { reservation.Id, reservation.CustomerId, reservation.VehicleId, reservation.ExpiresAtUtc, reservation.DepositAmount, reservation.Status });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

lifecycle.MapPost("/reservations/{id:guid}/confirm", async (Guid id, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    var reservation = await db.VehicleReservations.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (reservation is null) return Results.NotFound();
    try
    {
        reservation.Confirm();
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Confirm", "VehicleReservation", id.ToString()));
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { reservation.Id, reservation.Status, reservation.ConfirmedAtUtc });
    }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

lifecycle.MapPost("/reservations/{id:guid}/cancel", async (Guid id, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
    var reservation = await db.VehicleReservations.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (reservation is null) return Results.NotFound();
    var vehicle = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == reservation.VehicleId, ct);
    try
    {
        reservation.Cancel();
        if (vehicle?.Status == VehicleStatus.Reserved) vehicle.ChangeStatus(VehicleStatus.Available);
        if (reservation.DepositAmount > 0 &&
            await db.JournalEntries.AnyAsync(x => x.Number == $"RD-{reservation.Id:N}", ct))
            await PostAutomaticJournalAsync(db, $"RF-{reservation.Id:N}", $"رد عربون الحجز الملغى {reservation.Id}",
                ct, ("2100", reservation.DepositAmount, 0m, "إلغاء التزام عربون العميل"),
                ("1000", 0m, reservation.DepositAmount, "رد العربون إلى العميل"));
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Cancel", "VehicleReservation", id.ToString()));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { reservation.Id, reservation.Status });
    }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

lifecycle.MapPost("/reservations/{id:guid}/expire", async (Guid id, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
    var reservation = await db.VehicleReservations.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (reservation is null) return Results.NotFound();
    var vehicle = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == reservation.VehicleId, ct);
    try
    {
        reservation.Expire();
        if (vehicle?.Status == VehicleStatus.Reserved) vehicle.ChangeStatus(VehicleStatus.Available);
        if (reservation.DepositAmount > 0 &&
            await db.JournalEntries.AnyAsync(x => x.Number == $"RD-{reservation.Id:N}", ct))
            await PostAutomaticJournalAsync(db, $"RF-{reservation.Id:N}", $"رد عربون الحجز المنتهي {reservation.Id}",
                ct, ("2100", reservation.DepositAmount, 0m, "إلغاء التزام عربون العميل"),
                ("1000", 0m, reservation.DepositAmount, "رد العربون إلى العميل"));
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Expire", "VehicleReservation", id.ToString()));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { reservation.Id, reservation.Status });
    }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

lifecycle.MapPost("/reservations/{id:guid}/complete-sale", async (Guid id, ReservationCompleteSaleRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
    var reservation = await db.VehicleReservations.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (reservation is null) return Results.NotFound();
    var vehicle = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == reservation.VehicleId, ct);
    if (vehicle is null || vehicle.Status != VehicleStatus.Reserved)
        return Results.Conflict(new { message = "السيارة لم تعد محجوزة لهذه العملية." });
    if (reservation.Status != ReservationStatus.Confirmed || reservation.ExpiresAtUtc <= DateTime.UtcNow)
        return Results.Conflict(new { message = "يجب تأكيد الحجز وأن يكون سارياً قبل إتمام البيع." });
    if (reservation.DepositAmount > request.Amount)
        return Results.BadRequest(new { message = "العربون لا يمكن أن يتجاوز سعر البيع." });
    try
    {
        var sale = new Sale(vehicle.Id, request.Amount, reservation.CustomerId, request.Notes);
        sale.Confirm();
        vehicle.ChangeStatus(VehicleStatus.Sold);
        reservation.Complete();
        var invoice = new Invoice(sale.Id, sale.Amount, $"INV-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid():N}"[..25]);
        db.Sales.Add(sale);
        db.Invoices.Add(invoice);
        if (reservation.DepositAmount > 0)
        {
            invoice.RegisterPayment(reservation.DepositAmount);
            var depositPayment = new Payment(invoice.Id, reservation.DepositAmount, "ReservationDeposit", reservation.Id.ToString());
            db.Payments.Add(depositPayment);
            var depositWasCollected = await db.JournalEntries.AnyAsync(x => x.Number == $"RD-{reservation.Id:N}", ct);
            if (depositWasCollected)
                await PostAutomaticJournalAsync(db, $"RC-{depositPayment.Id:N}", $"تحويل عربون الحجز إلى دفعة فاتورة {reservation.Id}",
                    ct, ("2100", reservation.DepositAmount, 0m, "إقفال التزام عربون العميل"),
                    ("1100", 0m, reservation.DepositAmount, "تخفيض ذمم العميل بالعربون"));
            else
                await PostAutomaticJournalAsync(db, $"AM-{depositPayment.Id:N}", $"تسجيل عربون قديم عند إتمام الحجز {reservation.Id}",
                    ct, ("1000", reservation.DepositAmount, 0m, "تسجيل تحصيل العربون"),
                    ("1100", 0m, reservation.DepositAmount, "تخفيض ذمم العميل"));
        }
        await PostAutomaticJournalAsync(db, $"AS-{sale.Id:N}", $"تأكيد بيع السيارة المحجوزة {vehicle.Make} {vehicle.Model}",
            ct, ("1100", sale.Amount, 0m, "إثبات ذمة العميل"),
            ("4000", 0m, sale.Amount, "إثبات إيراد البيع"));
        if (vehicle.PurchasePrice > 0)
            await PostAutomaticJournalAsync(db, $"AC-{sale.Id:N}", $"إثبات تكلفة السيارة المباعة {vehicle.Make} {vehicle.Model}",
                ct, ("5000", vehicle.PurchasePrice, 0m, "تكلفة السيارة المباعة"),
                ("1200", 0m, vehicle.PurchasePrice, "تخفيض مخزون السيارات"));
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "CompleteSale", "VehicleReservation", id.ToString(), $"{invoice.Number}; deposit {reservation.DepositAmount}"));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { reservationId = reservation.Id, reservation.Status, saleId = sale.Id, invoiceId = invoice.Id, invoice.Number, invoice.TotalAmount, invoice.PaidAmount, balance = invoice.TotalAmount - invoice.PaidAmount });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

lifecycle.MapGet("/contracts", async (AutoProDbContext db, CancellationToken ct) =>
    Results.Ok(await db.VehicleContracts.AsNoTracking().OrderByDescending(x => x.CreatedAtUtc)
        .Select(x => new { x.Id, x.SaleId, x.Number, x.Terms, x.Status, x.CreatedAtUtc, x.SignedAtUtc }).ToListAsync(ct)));

lifecycle.MapPost("/contracts", async (ContractWriteRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    if (!await db.Sales.AnyAsync(x => x.Id == request.SaleId && x.Status == SaleStatus.Confirmed, ct))
        return Results.BadRequest(new { message = "لا يمكن إنشاء عقد إلا لعملية بيع مؤكدة." });
    try
    {
        var contract = new VehicleContract(request.SaleId, request.Number, request.Terms);
        db.VehicleContracts.Add(contract);
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Create", "VehicleContract", contract.Id.ToString(), contract.Number));
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/contracts/{contract.Id}", new { contract.Id, contract.SaleId, contract.Number, contract.Status });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
    catch (DbUpdateException) { return Results.Conflict(new { message = "يوجد عقد مسجل لهذه العملية أو رقم العقد مستخدم مسبقاً." }); }
}).RequireAuthorization("InventoryWrite");

lifecycle.MapPost("/contracts/{id:guid}/sign", async (Guid id, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    var contract = await db.VehicleContracts.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (contract is null) return Results.NotFound();
    try
    {
        contract.Sign();
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Sign", "VehicleContract", id.ToString()));
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { contract.Id, contract.Status, contract.SignedAtUtc });
    }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

lifecycle.MapGet("/returns", async (AutoProDbContext db, CancellationToken ct) =>
    Results.Ok(await db.VehicleReturns.AsNoTracking().OrderByDescending(x => x.RequestedAtUtc)
        .Select(x => new { x.Id, x.SaleId, x.RefundAmount, x.RetainedAmount, x.Reason, x.Status, x.RequestedAtUtc, x.ResolvedAtUtc, x.ResolutionNotes }).ToListAsync(ct)));

lifecycle.MapPost("/returns", async (ReturnWriteRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    var sale = await db.Sales.AsNoTracking().FirstOrDefaultAsync(x => x.Id == request.SaleId && x.Status == SaleStatus.Confirmed, ct);
    if (sale is null) return Results.BadRequest(new { message = "عملية البيع غير موجودة أو غير مؤكدة." });
    var invoice = await db.Invoices.AsNoTracking().FirstOrDefaultAsync(x => x.SaleId == request.SaleId, ct);
    if (invoice is null || request.RefundAmount > invoice.PaidAmount)
        return Results.BadRequest(new { message = "مبلغ الإرجاع لا يمكن أن يتجاوز المبلغ المحصل فعلياً." });
    try
    {
        var vehicleReturn = new VehicleReturn(request.SaleId, request.RefundAmount, request.Reason);
        db.VehicleReturns.Add(vehicleReturn);
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Request", "VehicleReturn", vehicleReturn.Id.ToString()));
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/returns/{vehicleReturn.Id}", new { vehicleReturn.Id, vehicleReturn.SaleId, vehicleReturn.RefundAmount, vehicleReturn.Status });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
    catch (DbUpdateException) { return Results.Conflict(new { message = "يوجد طلب إرجاع سابق لهذه العملية." }); }
}).RequireAuthorization("InventoryWrite");

lifecycle.MapPost("/returns/{id:guid}/approve", async (Guid id, ResolutionRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
    var vehicleReturn = await db.VehicleReturns.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (vehicleReturn is null) return Results.NotFound();
    var sale = await db.Sales.FirstOrDefaultAsync(x => x.Id == vehicleReturn.SaleId, ct);
    var vehicle = sale is null ? null : await db.Vehicles.FirstOrDefaultAsync(x => x.Id == sale.VehicleId, ct);
    var invoice = await db.Invoices.FirstOrDefaultAsync(x => x.SaleId == vehicleReturn.SaleId, ct);
    if (vehicle is null || invoice is null) return Results.Conflict(new { message = "السيارة أو الفاتورة المرتبطة بعملية الإرجاع غير موجودة." });
    try
    {
        var unpaidAmount = decimal.Round(invoice.TotalAmount - invoice.PaidAmount, 2);
        var retainedAmount = invoice.VoidForReturn(vehicleReturn.RefundAmount);
        var installmentPlan = await db.InstallmentPlans.FirstOrDefaultAsync(x => x.InvoiceId == invoice.Id, ct);
        if (installmentPlan?.Status == InstallmentPlanStatus.Active)
            installmentPlan.Cancel();
        vehicleReturn.Approve(request.Notes, retainedAmount);
        vehicle.ChangeStatus(VehicleStatus.Maintenance);
        var returnLines = new List<(string Code, decimal Debit, decimal Credit, string? Memo)>
        {
            ("4000", sale!.Amount, 0m, "عكس إيراد عملية البيع المرتجعة")
        };
        if (unpaidAmount > 0) returnLines.Add(("1100", 0m, unpaidAmount, "إلغاء الرصيد المستحق على العميل"));
        if (vehicleReturn.RefundAmount > 0) returnLines.Add(("1000", 0m, vehicleReturn.RefundAmount, "رد المبلغ إلى العميل"));
        if (retainedAmount > 0) returnLines.Add(("4100", 0m, retainedAmount, "إثبات المبلغ المحتفظ به"));
        await PostAutomaticJournalAsync(db, $"AR-{vehicleReturn.Id:N}", $"اعتماد إرجاع السيارة {vehicle.Make} {vehicle.Model}",
            ct, returnLines.ToArray());
        if (vehicle.PurchasePrice > 0)
            await PostAutomaticJournalAsync(db, $"AI-{vehicleReturn.Id:N}", $"إعادة السيارة المرتجعة إلى المخزون {vehicle.Make} {vehicle.Model}",
                ct, ("1200", vehicle.PurchasePrice, 0m, "إعادة تكلفة السيارة إلى المخزون"),
                ("5000", 0m, vehicle.PurchasePrice, "عكس تكلفة المبيعات"));
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Approve", "VehicleReturn", id.ToString(), $"Refund {vehicleReturn.RefundAmount}; retained {retainedAmount}; {request.Notes}"));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { vehicleReturn.Id, vehicleReturn.Status, vehicleReturn.ResolvedAtUtc, vehicleStatus = vehicle.Status });
    }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

lifecycle.MapPost("/returns/{id:guid}/reject", async (Guid id, ResolutionRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    var vehicleReturn = await db.VehicleReturns.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (vehicleReturn is null) return Results.NotFound();
    try
    {
        vehicleReturn.Reject(request.Notes);
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Reject", "VehicleReturn", id.ToString(), request.Notes));
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { vehicleReturn.Id, vehicleReturn.Status, vehicleReturn.ResolvedAtUtc });
    }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

var accounting = app.MapGroup("/api").WithTags("Accounting and ledger").RequireAuthorization("ManagementRead");

accounting.MapGet("/accounts", async (AutoProDbContext db, CancellationToken ct) =>
    Results.Ok(await db.LedgerAccounts.AsNoTracking().OrderBy(x => x.Code)
        .Select(x => new { x.Id, x.Code, x.Name, x.Type, x.IsActive }).ToListAsync(ct)));

accounting.MapPost("/accounts", async (LedgerAccountWriteRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    try
    {
        var account = new LedgerAccount(request.Code, request.Name, request.Type);
        db.LedgerAccounts.Add(account);
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Create", "LedgerAccount", account.Id.ToString(), account.Code));
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/accounts/{account.Id}", new { account.Id, account.Code, account.Name, account.Type, account.IsActive });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
    catch (DbUpdateException) { return Results.Conflict(new { message = "رمز الحساب مستخدم مسبقاً." }); }
}).RequireAuthorization("InventoryWrite");

accounting.MapPost("/accounts/{id:guid}/deactivate", async (Guid id, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    var account = await db.LedgerAccounts.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (account is null) return Results.NotFound();
    if (new[] { "1000", "1100", "1200", "2000", "2100", "3000", "4000", "4100", "5000" }.Contains(account.Code))
        return Results.Conflict(new { message = "لا يمكن إيقاف حساب نظام أساسي تعتمد عليه العمليات الآلية." });
    if (await db.Cashboxes.AnyAsync(x => x.LedgerAccountId == id && x.IsActive, ct))
        return Results.Conflict(new { message = "لا يمكن إيقاف حساب مرتبط بصندوق نشط." });
    account.Deactivate();
    db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Deactivate", "LedgerAccount", id.ToString()));
    await db.SaveChangesAsync(ct);
    return Results.Ok(new { account.Id, account.IsActive });
}).RequireAuthorization("InventoryWrite");

accounting.MapGet("/cashboxes", async (AutoProDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Cashboxes.AsNoTracking().OrderBy(x => x.Name)
        .Select(x => new { x.Id, x.Name, x.LedgerAccountId, x.CurrencyCode, x.IsActive }).ToListAsync(ct)));

accounting.MapPost("/cashboxes", async (CashboxWriteRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    var account = await db.LedgerAccounts.FirstOrDefaultAsync(x => x.Id == request.LedgerAccountId && x.IsActive, ct);
    if (account is null || account.Type != LedgerAccountType.Asset ||
        !account.Code.StartsWith("10", StringComparison.Ordinal))
        return Results.BadRequest(new { message = "اختر حساب نقدية أو بنك نشطاً (رمز حساب يبدأ بـ 10) للصندوق." });
    try
    {
        var cashbox = new Cashbox(request.Name, request.LedgerAccountId, request.CurrencyCode ?? "YER");
        db.Cashboxes.Add(cashbox);
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Create", "Cashbox", cashbox.Id.ToString()));
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/cashboxes/{cashbox.Id}", new { cashbox.Id, cashbox.Name, cashbox.LedgerAccountId, cashbox.CurrencyCode });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
    catch (DbUpdateException) { return Results.Conflict(new { message = "هذا الحساب مرتبط بصندوق آخر." }); }
}).RequireAuthorization("InventoryWrite");

accounting.MapGet("/cashboxes/{id:guid}/balance", async (Guid id, AutoProDbContext db, CancellationToken ct) =>
{
    var cashbox = await db.Cashboxes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
    if (cashbox is null) return Results.NotFound();
    var balance = await (from line in db.JournalEntryLines.AsNoTracking()
                         join entry in db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
                         where line.LedgerAccountId == cashbox.LedgerAccountId && entry.Status == JournalEntryStatus.Posted
                         select line.Debit - line.Credit).SumAsync(ct);
    return Results.Ok(new { cashbox.Id, cashbox.Name, cashbox.CurrencyCode, balance });
});

accounting.MapGet("/journal-entries", async (AutoProDbContext db, CancellationToken ct) =>
    Results.Ok(await db.JournalEntries.AsNoTracking().OrderByDescending(x => x.EntryDateUtc)
        .Select(x => new { x.Id, x.Number, x.Description, x.EntryDateUtc, x.Status, debitTotal = x.Lines.Sum(line => line.Debit), creditTotal = x.Lines.Sum(line => line.Credit) }).ToListAsync(ct)));

accounting.MapPost("/journal-entries", async (JournalEntryWriteRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    if (request.Lines is null || request.Lines.Count < 2)
        return Results.BadRequest(new { message = "القيد المحاسبي يحتاج إلى سطرين على الأقل." });
    var accountIds = request.Lines.Select(x => x.LedgerAccountId).Distinct().ToList();
    var activeAccounts = await db.LedgerAccounts.Where(x => accountIds.Contains(x.Id) && x.IsActive).Select(x => x.Id).ToListAsync(ct);
    if (activeAccounts.Count != accountIds.Count)
        return Results.BadRequest(new { message = "يوجد حساب غير موجود أو غير نشط في القيد." });
    try
    {
        var entry = new JournalEntry(request.Number, request.Description, request.EntryDateUtc);
        foreach (var line in request.Lines) entry.AddLine(line.LedgerAccountId, line.Debit, line.Credit, line.Memo);
        entry.Post();
        db.JournalEntries.Add(entry);
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Post", "JournalEntry", entry.Id.ToString(), entry.Number));
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/journal-entries/{entry.Id}", new { entry.Id, entry.Number, entry.Status, debitTotal = entry.Lines.Sum(x => x.Debit), creditTotal = entry.Lines.Sum(x => x.Credit) });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
    catch (DbUpdateException) { return Results.Conflict(new { message = "رقم القيد مستخدم مسبقاً أو تعذر حفظ القيد." }); }
}).RequireAuthorization("InventoryWrite");

accounting.MapGet("/installment-plans", async (AutoProDbContext db, CancellationToken ct) =>
    Results.Ok(await (from plan in db.InstallmentPlans.AsNoTracking()
        join invoice in db.Invoices.AsNoTracking() on plan.InvoiceId equals invoice.Id
        orderby plan.CreatedAtUtc descending
        select new { plan.Id, plan.InvoiceId, plan.TotalAmount, plan.Status,
            paidAmount = plan.Installments.Sum(i => i.PaidAmount),
            balance = invoice.Status == InvoiceStatus.Refunded ? 0m : plan.TotalAmount - plan.Installments.Sum(i => i.PaidAmount),
            installments = plan.Installments.OrderBy(i => i.Sequence).Select(i => new { i.Id, i.Sequence, i.DueAtUtc, i.Amount, i.PaidAmount, i.Status }) }).ToListAsync(ct)));

accounting.MapPost("/invoices/{id:guid}/installment-plans", async (Guid id, InstallmentPlanWriteRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    var invoice = await db.Invoices.FirstOrDefaultAsync(x => x.Id == id, ct);
    if (invoice is null) return Results.NotFound();
    if (await db.InstallmentPlans.AnyAsync(x => x.InvoiceId == id, ct))
        return Results.Conflict(new { message = "تم إنشاء خطة أقساط لهذه الفاتورة مسبقاً." });
    var balance = invoice.TotalAmount - invoice.PaidAmount;
    if (balance <= 0) return Results.Conflict(new { message = "الفاتورة لا تحتوي على رصيد مستحق للتقسيط." });
    try
    {
        var plan = new InstallmentPlan(invoice.Id, balance, request.InstallmentCount, request.FirstDueAtUtc);
        db.InstallmentPlans.Add(plan);
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "Create", "InstallmentPlan", plan.Id.ToString()));
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/installment-plans/{plan.Id}", new { plan.Id, plan.InvoiceId, plan.TotalAmount, plan.Status, installments = plan.Installments.Select(x => new { x.Sequence, x.DueAtUtc, x.Amount }) });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

accounting.MapPost("/installment-plans/{id:guid}/payments", async (Guid id, InstallmentPaymentRequest request, AutoProDbContext db, ClaimsPrincipal principal, CancellationToken ct) =>
{
    await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
    var plan = await db.InstallmentPlans.Include(x => x.Installments).FirstOrDefaultAsync(x => x.Id == id, ct);
    if (plan is null) return Results.NotFound();
    var invoice = await db.Invoices.FirstOrDefaultAsync(x => x.Id == plan.InvoiceId, ct);
    if (invoice is null) return Results.Conflict(new { message = "الفاتورة المرتبطة بخطة الأقساط غير موجودة." });
    try
    {
        plan.RegisterPayment(request.Amount);
        invoice.RegisterPayment(request.Amount);
        var payment = new Payment(invoice.Id, request.Amount, string.IsNullOrWhiteSpace(request.Method) ? "Installment" : request.Method, plan.Id.ToString());
        db.Payments.Add(payment);
        await PostAutomaticJournalAsync(db, $"AM-{payment.Id:N}", $"تحصيل قسط الفاتورة {invoice.Number}",
            ct, ("1000", payment.Amount, 0m, $"تحصيل قسط بواسطة {payment.Method}"),
            ("1100", 0m, payment.Amount, "تخفيض ذمم العميل"));
        db.AuditEntries.Add(new AuditEntry(principal.Identity?.Name ?? "unknown", "InstallmentPayment", "InstallmentPlan", plan.Id.ToString(), payment.Amount.ToString(CultureInfo.InvariantCulture)));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { plan.Id, plan.Status, paidAmount = plan.PaidAmount, balance = plan.Balance, invoice.PaidAmount, invoiceBalance = invoice.TotalAmount - invoice.PaidAmount });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
}).RequireAuthorization("InventoryWrite");

accounting.MapGet("/customers/{id:guid}/debt", async (Guid id, AutoProDbContext db, CancellationToken ct) =>
{
    var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
    if (customer is null) return Results.NotFound();
    var invoices = await (from sale in db.Sales.AsNoTracking()
                          join invoice in db.Invoices.AsNoTracking() on sale.Id equals invoice.SaleId
                          where sale.CustomerId == id
                          select new { invoice.Id, invoice.Number, invoice.TotalAmount, invoice.PaidAmount,
                              balance = invoice.Status == InvoiceStatus.Refunded ? 0m : invoice.TotalAmount - invoice.PaidAmount, invoice.Status }).ToListAsync(ct);
    return Results.Ok(new { customer.Id, customer.Name, totalDebt = invoices.Sum(x => x.balance), invoices });
});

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

static async Task PostAutomaticJournalAsync(
    AutoProDbContext db,
    string number,
    string description,
    CancellationToken cancellationToken,
    params (string Code, decimal Debit, decimal Credit, string? Memo)[] lines)
{
    if (await db.JournalEntries.AnyAsync(x => x.Number == number, cancellationToken))
        throw new InvalidOperationException($"Automatic journal entry '{number}' has already been recorded.");

    var codes = lines.Select(x => x.Code).Distinct().ToArray();
    var accounts = await db.LedgerAccounts
        .Where(x => codes.Contains(x.Code) && x.IsActive)
        .ToDictionaryAsync(x => x.Code, cancellationToken);
    if (accounts.Count != codes.Length)
        throw new InvalidOperationException("A required default accounting account is missing or inactive.");

    var entry = new JournalEntry(number, description, DateTime.UtcNow);
    foreach (var line in lines)
        entry.AddLine(accounts[line.Code].Id, line.Debit, line.Credit, line.Memo);
    entry.Post();
    db.JournalEntries.Add(entry);
}


var reports = app.MapGroup("/api/reports").WithTags("Reports").RequireAuthorization("ManagementRead");

reports.MapGet("/summary", async (AutoProDbContext db, DateTime? from, DateTime? to, CancellationToken ct) =>
{
    if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date)
        return Results.BadRequest(new { message = "تاريخ البداية يجب ألا يتجاوز تاريخ النهاية." });
    var start = from?.Date;
    var endExclusive = to?.Date.AddDays(1);
    var sales =
        from sale in db.Sales.AsNoTracking()
        join vehicle in db.Vehicles.AsNoTracking() on sale.VehicleId equals vehicle.Id
        where sale.Status == SaleStatus.Confirmed &&
              !db.VehicleReturns.Any(r => r.SaleId == sale.Id && r.Status == VehicleReturnStatus.Approved)
        select new { sale.Amount, sale.ConfirmedAtUtc, vehicle.PurchasePrice };
    if (start.HasValue) sales = sales.Where(x => x.ConfirmedAtUtc >= start.Value);
    if (endExclusive.HasValue) sales = sales.Where(x => x.ConfirmedAtUtc < endExclusive.Value);
    var salesCount = await sales.CountAsync(ct);
    var salesTotal = await sales.SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
    var estimatedCost = await sales.SumAsync(x => (decimal?)x.PurchasePrice, ct) ?? 0m;
    var receivedPurchases = db.Purchases.AsNoTracking().Where(x => x.Status == PurchaseStatus.Received);
    if (start.HasValue) receivedPurchases = receivedPurchases.Where(x => x.ReceivedAtUtc >= start.Value);
    if (endExclusive.HasValue) receivedPurchases = receivedPurchases.Where(x => x.ReceivedAtUtc < endExclusive.Value);
    var receivables = await db.Invoices.AsNoTracking()
        .Where(x => x.Status != InvoiceStatus.Refunded)
        .SumAsync(x => (decimal?)(x.TotalAmount - x.PaidAmount), ct) ?? 0m;
    var payables = await (from line in db.JournalEntryLines.AsNoTracking()
                          join entry in db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
                          join account in db.LedgerAccounts.AsNoTracking() on line.LedgerAccountId equals account.Id
                          where account.Code == "2000" && entry.Status == JournalEntryStatus.Posted
                          select line.Credit - line.Debit).SumAsync(ct);
    return Results.Ok(new
    {
        salesCount,
        salesTotal,
        estimatedCost,
        estimatedGrossProfit = salesTotal - estimatedCost,
        receivedPurchasesTotal = await receivedPurchases.SumAsync(x => (decimal?)x.Amount, ct) ?? 0m,
        availableVehicles = await db.Vehicles.CountAsync(x => x.Status == VehicleStatus.Available, ct),
        reservedVehicles = await db.Vehicles.CountAsync(x => x.Status == VehicleStatus.Reserved, ct),
        soldVehicles = await db.Vehicles.CountAsync(x => x.Status == VehicleStatus.Sold, ct),
        inventoryCostValue = await db.Vehicles.Where(x => x.Status != VehicleStatus.Sold).SumAsync(x => (decimal?)x.PurchasePrice, ct) ?? 0m,
        receivables,
        payables
    });
});

reports.MapGet("/sales", async (AutoProDbContext db, DateTime? from, DateTime? to, int page = 1, int pageSize = 50, CancellationToken ct = default) =>
{
    if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date)
        return Results.BadRequest(new { message = "تاريخ البداية يجب ألا يتجاوز تاريخ النهاية." });
    page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
    var q = from sale in db.Sales.AsNoTracking()
            join vehicle in db.Vehicles.AsNoTracking() on sale.VehicleId equals vehicle.Id
            join customer0 in db.Customers.AsNoTracking() on sale.CustomerId equals customer0.Id into customers
            from customer in customers.DefaultIfEmpty()
            where sale.Status == SaleStatus.Confirmed &&
                  !db.VehicleReturns.Any(r => r.SaleId == sale.Id && r.Status == VehicleReturnStatus.Approved)
            select new { sale.Id, sale.Amount, sale.ConfirmedAtUtc, vehicle.Make, vehicle.Model, vehicle.ModelYear, vehicle.PurchasePrice, CustomerName = customer == null ? "عميل نقدي" : customer.Name };
    if (from.HasValue) q = q.Where(x => x.ConfirmedAtUtc >= from.Value.Date);
    if (to.HasValue) q = q.Where(x => x.ConfirmedAtUtc < to.Value.Date.AddDays(1));
    var totalCount = await q.CountAsync(ct);
    var items = await q.OrderByDescending(x => x.ConfirmedAtUtc).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
    return Results.Ok(new { items, page, pageSize, totalCount });
});

reports.MapGet("/purchases", async (AutoProDbContext db, DateTime? from, DateTime? to, int page = 1, int pageSize = 50, CancellationToken ct = default) =>
{
    if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date)
        return Results.BadRequest(new { message = "تاريخ البداية يجب ألا يتجاوز تاريخ النهاية." });
    page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
    var q = from purchase in db.Purchases.AsNoTracking()
            join supplier in db.Suppliers.AsNoTracking() on purchase.SupplierId equals supplier.Id
            join vehicle in db.Vehicles.AsNoTracking() on purchase.VehicleId equals vehicle.Id
            where purchase.Status == PurchaseStatus.Received
            select new { purchase.Id, purchase.Amount, purchase.ReceivedAtUtc, SupplierName = supplier.Name, vehicle.Make, vehicle.Model, vehicle.ModelYear, purchase.Reference };
    if (from.HasValue) q = q.Where(x => x.ReceivedAtUtc >= from.Value.Date);
    if (to.HasValue) q = q.Where(x => x.ReceivedAtUtc < to.Value.Date.AddDays(1));
    var totalCount = await q.CountAsync(ct);
    var items = await q.OrderByDescending(x => x.ReceivedAtUtc).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
    return Results.Ok(new { items, page, pageSize, totalCount });
});

reports.MapGet("/inventory", async (AutoProDbContext db, CancellationToken ct) =>
{
    var items = await db.Vehicles.AsNoTracking().OrderBy(x => x.Make).ThenBy(x => x.Model)
        .Select(x => new { x.Id, x.Make, x.Model, x.ModelYear, x.Vin, x.PlateNumber, status = x.Status.ToString(), x.PurchasePrice, x.AskingPrice, expectedMargin = x.AskingPrice - x.PurchasePrice })
        .ToListAsync(ct);
    return Results.Ok(new { items, count = items.Count, costValue = items.Where(x => x.status != "Sold").Sum(x => x.PurchasePrice), askingValue = items.Where(x => x.status != "Sold").Sum(x => x.AskingPrice) });
});

reports.MapGet("/ledger", async (AutoProDbContext db, DateTime? from, DateTime? to, CancellationToken ct) =>
{
    if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date)
        return Results.BadRequest(new { message = "تاريخ البداية يجب ألا يتجاوز تاريخ النهاية." });
    var q = from line in db.JournalEntryLines.AsNoTracking()
            join entry in db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
            join account in db.LedgerAccounts.AsNoTracking() on line.LedgerAccountId equals account.Id
            where entry.Status == JournalEntryStatus.Posted
            select new { account.Code, AccountName = account.Name, entry.EntryDateUtc, entry.Number, entry.Description, line.Debit, line.Credit };
    if (from.HasValue) q = q.Where(x => x.EntryDateUtc >= from.Value.Date);
    if (to.HasValue) q = q.Where(x => x.EntryDateUtc < to.Value.Date.AddDays(1));
    var totalCount = await q.CountAsync(ct);
    var accounts = await q.GroupBy(x => new { x.Code, x.AccountName }).Select(g => new
    {
        g.Key.Code, g.Key.AccountName, debit = g.Sum(x => x.Debit), credit = g.Sum(x => x.Credit), balance = g.Sum(x => x.Debit - x.Credit)
    }).OrderBy(x => x.Code).ToListAsync(ct);
    var rows = await q.OrderByDescending(x => x.EntryDateUtc).Take(1000).ToListAsync(ct);
    return Results.Ok(new { accounts, entries = rows, totalCount, entriesTruncated = totalCount > rows.Count });
});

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
    decimal? PurchasePrice,
    decimal AskingPrice,
    string? Notes,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record VehicleImageResponse(Guid Id, string FileName, string ContentType, long SizeBytes, DateTime CreatedAtUtc);

public sealed record CustomerWriteRequest(string Name, string? Phone, string? Email, string? Address);
public sealed record SupplierWriteRequest(string Name, string? Phone, string? Email, string? Address);\npublic sealed record SupplierPaymentWriteRequest(decimal Amount, string Method, string? Reference);
public sealed record PurchaseWriteRequest(Guid SupplierId, Guid VehicleId, decimal Amount, string? Reference);
public sealed record SaleWriteRequest(Guid VehicleId, decimal Amount, Guid? CustomerId, string? Notes);
public sealed record PaymentWriteRequest(decimal Amount, string Method, string? Reference);

public sealed record ReservationWriteRequest(Guid CustomerId, Guid VehicleId, DateTime ExpiresAtUtc, decimal DepositAmount, string? Notes);
public sealed record ReservationCompleteSaleRequest(decimal Amount, string? Notes);
public sealed record ContractWriteRequest(Guid SaleId, string Number, string Terms);
public sealed record ReturnWriteRequest(Guid SaleId, decimal RefundAmount, string Reason);
public sealed record ResolutionRequest(string? Notes);

public sealed record LedgerAccountWriteRequest(string Code, string Name, LedgerAccountType Type);
public sealed record CashboxWriteRequest(string Name, Guid LedgerAccountId, string? CurrencyCode);
public sealed record JournalEntryLineWriteRequest(Guid LedgerAccountId, decimal Debit, decimal Credit, string? Memo);
public sealed record JournalEntryWriteRequest(string Number, string Description, DateTime EntryDateUtc, List<JournalEntryLineWriteRequest> Lines);
public sealed record InstallmentPlanWriteRequest(int InstallmentCount, DateTime FirstDueAtUtc);
public sealed record InstallmentPaymentRequest(decimal Amount, string? Method);
