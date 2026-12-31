using Microsoft.EntityFrameworkCore;
using Mis.CommonHosting.EntityFramework.Model;

namespace Mis.CommonHosting.EntityFramework;

public class AppDbContext : DbContext
{
    public DbSet<User> Users => Set<User>();

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }
}
