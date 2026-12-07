using Microsoft.AspNetCore.Identity;

namespace Shop.Api.Admin;

public static class Roles
{
    public const string Admin = "Admin";

    // ponytail: created but not assigned; a signed-in non-admin is a customer. MapIdentityApi's register endpoint
    // has no hook to add the role, so assign it (custom register endpoint) once a feature needs to check it.
    public const string Customer = "Customer";
}

/// <summary>Creates the roles and the admin from Admin:Email / Admin:Password, if configured. Safe to run on every start.</summary>
public static class AdminSeed
{
    public static async Task Run(IServiceProvider services, IConfiguration config)
    {
        var email = config["Admin:Email"];
        var password = config["Admin:Password"];
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password)) return;

        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in new[] { Roles.Admin, Roles.Customer })
            if (!await roles.RoleExistsAsync(role))
                Check(await roles.CreateAsync(new IdentityRole(role)));

        var users = services.GetRequiredService<UserManager<IdentityUser>>();
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new IdentityUser { UserName = email, Email = email, EmailConfirmed = true };
            Check(await users.CreateAsync(user, password));
        }
        if (!await users.IsInRoleAsync(user, Roles.Admin))
            Check(await users.AddToRoleAsync(user, Roles.Admin));
    }

    static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException("Admin seed failed: " + string.Join("; ", result.Errors.Select(e => e.Description)));
    }
}
