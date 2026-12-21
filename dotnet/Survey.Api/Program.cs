using Microsoft.AspNetCore.Authentication.JwtBearer;
using Survey.Api;

var app = SurveyApiHost.Create(args, builder =>
{
    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
    {
        options.Authority = builder.Configuration["Authentication:Authority"]
            ?? throw new InvalidOperationException("Authentication:Authority is required.");
        options.Audience = builder.Configuration["Authentication:Audience"]
            ?? throw new InvalidOperationException("Authentication:Audience is required.");
        options.MapInboundClaims = false;
        options.RequireHttpsMetadata = true;
    });
});
app.Run();
