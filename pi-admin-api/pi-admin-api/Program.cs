using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using pi_admin_api.Models.Photos;
using pi_admin_api.Services;
using pi_admin_api.Services.Interfaces;
using pi_admin_api.Repositories;
using pi_admin_api.Repositories.Interfaces;
using pi_admin_api.Data;
using System.Text;

DotNetEnv.Env.Load();

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

builder.Services.AddEndpointsApiExplorer();

//
#region swagger
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Ide csak a JWT tokent �rd be, Bearer prefix n�lk�l."
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});
#endregion
//

var jwtKey = builder.Configuration["Jwt:Key"];

if (string.IsNullOrWhiteSpace(jwtKey))
{
    throw new Exception("Jwt:Key nincs be�ll�tva.");
}
//
#region Jwt
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,

            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],

            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtKey)
            )
        };
    });
#endregion
//

//
#region Services
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<ISystemService, SystemService>();

builder.Services.AddSingleton<StorageSummaryService>();
builder.Services.AddSingleton<IHDSentinelService, HDSentinelService>();
builder.Services.AddSingleton<DiskDiagnosticsCache>();
builder.Services.AddScoped<StorageDetailService>();
builder.Services.AddSingleton<PhotoDatabase>();
builder.Services.AddSingleton<StorageDatabase>();
builder.Services.AddSingleton<IPhotoIndexService, PhotoIndexService>();
builder.Services.AddSingleton<IPhotoThumbnailService, PhotoThumbnailService>();
builder.Services.AddSingleton<IPhotoThumbnailGenerationService, PhotoThumbnailGenerationService>();
builder.Services.AddSingleton<IPhotoPreviewService, PhotoPreviewService>();
builder.Services.AddSingleton<PhotoWatcherService>();
builder.Services.AddSingleton<IPhotoWatcherService>(provider => provider.GetRequiredService<PhotoWatcherService>());
builder.Services.AddHostedService<PhotoWatcherService>(provider => provider.GetRequiredService<PhotoWatcherService>());
builder.Services.AddSingleton<INasConfigService, NasConfigService>();
builder.Services.AddSingleton<IStorageGuard, StorageGuard>();
builder.Services.AddSingleton<IPhotoOperationGuard, PhotoOperationGuard>();
builder.Services.AddSingleton<IPhotoCacheCleanupService, PhotoCacheCleanupService>();
builder.Services.AddSingleton<IPhotoCacheGuard, PhotoCacheGuard>();
builder.Services.AddSingleton<IPhotoSyncService, PhotoSyncService>();
builder.Services.AddSingleton<IPhotoLibraryIdentityService, PhotoLibraryIdentityService>();
builder.Services.AddSingleton<IPhotoPreviewCacheService, PhotoPreviewCacheService>();
builder.Services.AddSingleton<IPhotoCacheStorageGuard, PhotoCacheStorageGuard>();
builder.Services.AddSingleton<IStoragePowerService, StoragePowerService>();

builder.Services
    .AddOptions<PhotoOptions>()
    .Bind(builder.Configuration.GetSection("Photos"))
    .Validate(
        options => !string.IsNullOrWhiteSpace(options.RootPath)
            && Path.IsPathFullyQualified(options.RootPath),
        "Photos:RootPath must be an absolute path."
    )
    .ValidateOnStart();

builder.Services.AddSingleton<IPhotoService, PhotoService>();
#endregion
//
#region Repositories
builder.Services.AddSingleton<IPhotoRepository, PhotoRepository>();
builder.Services.AddSingleton<IPhotoPendingChangeRepository, PhotoPendingChangeRepository>();
builder.Services.AddSingleton<IDiskDiagnosticsRepository, DiskDiagnosticsRepository>();
#endregion

//
#region cors
builder.Services.AddCors(options =>
{
    options.AddPolicy("AppCors", policy =>
    {
        policy.WithOrigins(
            "http://localhost:5173",
            "http://127.0.0.1:5173",
            "http://mininas-ssd"
        )
        .AllowAnyHeader()
        .AllowAnyMethod();
    });
});
#endregion
//

builder.Services.AddAuthorization();

var app = builder.Build();

#region Photo subsystem initialization

try
{
    var nasConfigService =
        app.Services.GetRequiredService<INasConfigService>();

    var photoDatabase =
        app.Services.GetRequiredService<PhotoDatabase>();

    photoDatabase.Initialize();

    app.Logger.LogInformation(
        "Photo database initialized successfully.");

    var photoConfig = nasConfigService.GetPhotoConfig();

    if (photoConfig.Enabled)
    {
        var identityService =
            app.Services.GetRequiredService<IPhotoLibraryIdentityService>();

        identityService.Validate(
            photoConfig.StorageUuid,
            photoConfig.RelativePath);

        app.Logger.LogInformation(
            "Photo library identity validated successfully.");
    }

    var cacheStorageGuard =
        app.Services.GetRequiredService<IPhotoCacheStorageGuard>();

    cacheStorageGuard.ValidateStorage();

    app.Logger.LogInformation(
        "Photo cache storage validated successfully: {CacheRoot}",
        cacheStorageGuard.CacheRoot);
}
catch (Exception ex)
{
    app.Logger.LogCritical(
        ex,
        "Failed to initialize photo subsystem.");

    throw;
}

#endregion

#region Storage subsystem initialization

try
{
    var storageDatabase =
        app.Services.GetRequiredService<StorageDatabase>();

    storageDatabase.Initialize();

    app.Logger.LogInformation(
        "Storage database initialized successfully.");

    app.Services.GetRequiredService<DiskDiagnosticsCache>();
}
catch (Exception ex)
{
    app.Logger.LogCritical(ex, "Failed to initialize storage subsystem.");

    throw;
}

#endregion

app.UseSwagger();
app.UseSwaggerUI();

app.UseHttpsRedirection();

app.UseCors("AppCors");

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();