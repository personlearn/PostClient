using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using PostClient.Data;

namespace PostClient.Api.Endpoints;

public static partial class ProjectVariableEndpoints
{
    public sealed record VariableInput(string? Value);
    public sealed record ResolveInput(string? Environment, string?[]? Names);
    private sealed record VariableName(string Name, bool Inherited);

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_.-]{0,63}\z")]
    private static partial Regex VariableNamePattern();

    public static void MapProjectVariablesApi(this WebApplication app)
    {
        var group = app.MapGroup("/api/projects/{projectId}/variables");
        group.MapGet("", List);
        group.MapPut("/{name}", Set);
        group.MapDelete("/{name}", Delete);
        group.MapPost("/resolve", Resolve);
    }

    private static IResult List(string projectId, string? environment, IDbContextFactory<PostClientDbContext> factory)
    {
        using var db = factory.CreateDbContext();
        var error = LoadScope(db, projectId, environment, out var scope);
        if (error is not null) return error;
        var names = ForScope(db, projectId, scope)
            .Select(v => new VariableName(v.Name, v.EnvironmentId != scope))
            .AsEnumerable().OrderBy(v => v.Inherited).DistinctBy(v => v.Name)
            .OrderBy(v => v.Name, StringComparer.Ordinal).ToArray();
        return Results.Ok(names);
    }

    private static IResult Set(string projectId, string name, string? environment, VariableInput input,
        IDbContextFactory<PostClientDbContext> factory, IDataProtectionProvider protection)
    {
        if (!VariableNamePattern().IsMatch(name)) return ApiResults.Error("变量名称使用字母或下划线开头，可包含数字、点和短横线（最多 64 字符）", 400);
        if (input.Value is not { Length: > 0 and <= 8192 }) return ApiResults.Error("请填写变量值（最多 8192 字符）", 400);
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        var error = LoadScope(db, projectId, environment, out var scope);
        if (error is not null) return error;
        var variable = db.ProjectVariables.Find(projectId, scope, name);
        if (variable is null)
        {
            variable = new ProjectVariable { ProjectId = projectId, EnvironmentId = scope, Name = name };
            db.ProjectVariables.Add(variable);
        }
        variable.ProtectedValue = Protector(protection, variable).Protect(input.Value);
        db.SaveChanges();
        transaction.Commit();
        return Results.NoContent();
    }

    private static IResult Delete(string projectId, string name, string? environment, IDbContextFactory<PostClientDbContext> factory)
    {
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        var error = LoadScope(db, projectId, environment, out var scope);
        if (error is not null) return error;
        db.ProjectVariables.Where(v => v.ProjectId == projectId && v.EnvironmentId == scope && v.Name == name).ExecuteDelete();
        transaction.Commit();
        return Results.NoContent();
    }

    private static IResult Resolve(string projectId, ResolveInput input, IDbContextFactory<PostClientDbContext> factory,
        IDataProtectionProvider protection)
    {
        if (input.Names is not { Length: > 0 and <= 100 } || input.Names.Any(name => name is null || !VariableNamePattern().IsMatch(name)))
            return ApiResults.Error("每次调试可解析 1–100 个有效变量名", 400);
        using var db = factory.CreateDbContext();
        var error = LoadScope(db, projectId, input.Environment, out var scope);
        if (error is not null) return error;
        var names = input.Names.Distinct(StringComparer.Ordinal).ToArray();
        var rows = ForScope(db, projectId, scope).Where(v => names.Contains(v.Name))
            .AsEnumerable().OrderBy(v => v.EnvironmentId != scope).DistinctBy(v => v.Name)
            .ToDictionary(v => v.Name, StringComparer.Ordinal);
        var missing = names.Where(name => !rows.ContainsKey(name!)).ToArray();
        if (missing.Length > 0) return ApiResults.Error($"当前环境缺少变量：{string.Join("、", missing)}", 400);

        try
        {
            return Results.Ok(rows.ToDictionary(row => row.Key,
                row => Protector(protection, row.Value).Unprotect(row.Value.ProtectedValue), StringComparer.Ordinal));
        }
        catch (CryptographicException)
        {
            return ApiResults.Error("无法读取项目变量，请管理员重新设置相关变量", 500);
        }
    }

    private static IDataProtector Protector(IDataProtectionProvider protection, ProjectVariable variable) =>
        protection.CreateProtector("PostClient.ProjectVariables.v1", variable.ProjectId, "environment:" + variable.EnvironmentId, variable.Name);

    private static IQueryable<ProjectVariable> ForScope(PostClientDbContext db, string projectId, string scope) =>
        db.ProjectVariables.AsNoTracking().Where(v => v.ProjectId == projectId && (v.EnvironmentId == "" || v.EnvironmentId == scope));

    private static IResult? LoadScope(PostClientDbContext db, string projectId, string? environment, out string scope)
    {
        scope = "";
        var project = db.Projects.AsNoTracking().SingleOrDefault(p => p.Id == projectId);
        if (project is null) return ApiResults.Error("项目不存在", 404);
        if (string.IsNullOrWhiteSpace(environment)) return null;
        var selected = project.FindEnvironment(environment);
        if (selected is null) return ApiResults.Error("项目环境不存在", 400);
        scope = selected.Id;
        return null;
    }
}
