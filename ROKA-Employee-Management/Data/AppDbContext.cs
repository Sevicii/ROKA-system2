using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Models.Entities;

namespace ROKA_Employee_Management.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public DbSet<Employee> Employees => Set<Employee>();
        public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
        public DbSet<EmployeeRequest> EmployeeRequests => Set<EmployeeRequest>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Employee>(e =>
            {
                e.HasIndex(x => x.Email).IsUnique();
                e.Property(x => x.DailyRate).HasPrecision(10, 2).HasDefaultValue(800m);
            });

            modelBuilder.Entity<LeaveType>(e =>
            {
                e.HasIndex(x => x.Name).IsUnique();
                e.Property(x => x.AnnualDays).HasPrecision(5, 2);

                // Reference data - created with the database.
                e.HasData(
                    new LeaveType { Id = 1, Name = "Vacation Leave", AnnualDays = 15, PolicyNote = "Expires Dec 31, {year}" },
                    new LeaveType { Id = 2, Name = "Sick Leave", AnnualDays = 5, PolicyNote = "No rollover" },
                    new LeaveType { Id = 3, Name = "Emergency Leave", AnnualDays = 3, PolicyNote = "Unused days reset" });
            });

            modelBuilder.Entity<EmployeeRequest>(e =>
            {
                // Stored as readable text ("Pending", "Overtime") instead of 0 / 1 / 2.
                e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
                e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);

                e.Property(x => x.Days).HasPrecision(5, 2);
                e.Property(x => x.Allowance).HasPrecision(10, 2);
                e.Property(x => x.Hours).HasPrecision(5, 2);

                e.HasIndex(x => new { x.EmployeeId, x.StartDate });

                e.HasOne(x => x.Employee)
                 .WithMany(x => x.Requests)
                 .HasForeignKey(x => x.EmployeeId)
                 .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(x => x.LeaveType)
                 .WithMany()
                 .HasForeignKey(x => x.LeaveTypeId)
                 .OnDelete(DeleteBehavior.Restrict);
            });
        }
    }
}
