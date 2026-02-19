using InsuranceClaimsAPI.Data;
using InsuranceClaimsAPI.DTO;
using InsuranceClaimsAPI.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Data.Common;

namespace InsuranceClaimsAPI.Services
{
    public class DashboardService : IDashboardService
    {
        private readonly ApplicationDbContext _context;

        public DashboardService(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<DashboardFamilyRegistrationsDto> GetFamilyRegistrationsAsync(DashboardFilterDto? filter = null)
        {
            var fromDate = filter?.FromDate ?? DateTime.UtcNow.AddMonths(-6);
            var toDate = filter?.ToDate ?? DateTime.UtcNow;

            // Optimized SQL query using raw SQL for better performance
            var sql = @"
                SELECT 
                    YEAR(AddDate) AS Year,
                    MONTH(AddDate) AS Month,
                    COUNT(*) AS Value
                FROM Member
                WHERE IsActive = 1 
                    AND IsDelete = 0 
                    AND IsPrimaryMem = 1
                    AND AddDate >= @FromDate 
                    AND AddDate <= @ToDate
                GROUP BY YEAR(AddDate), MONTH(AddDate)
                ORDER BY Year, Month";

            var monthlyData = new List<MonthlyDataResult>();
            using (var command = _context.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = sql;
                command.Parameters.Add(new SqlParameter("@FromDate", fromDate));
                command.Parameters.Add(new SqlParameter("@ToDate", toDate));
                _context.Database.OpenConnection();
                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        monthlyData.Add(new MonthlyDataResult
                        {
                            Year = reader.GetInt32(0),
                            Month = reader.GetInt32(1),
                            Value = reader.GetInt32(2)
                        });
                    }
                }
            }

            var groupedData = monthlyData
                .Select(m => new
                {
                    Year = m.Year,
                    Month = m.Month,
                    Label = new DateTime(m.Year, m.Month, 1).ToString("MMM"),
                    Value = m.Value
                })
                .OrderBy(x => new DateTime(x.Year, x.Month, 1))
                .ToList();

            // Ensure we have data for all months in range
            var allMonths = new List<string>();
            var allValues = new List<decimal>();
            var currentDate = new DateTime(fromDate.Year, fromDate.Month, 1);
            var endDate = new DateTime(toDate.Year, toDate.Month, 1);

            while (currentDate <= endDate)
            {
                var monthLabel = currentDate.ToString("MMM");
                allMonths.Add(monthLabel);
                var data = groupedData.FirstOrDefault(d => d.Label == monthLabel);
                allValues.Add(data != null ? (decimal)data.Value : 0);
                currentDate = currentDate.AddMonths(1);
            }

            var totalRegistrations = await _context.Member
                .Where(m => m.IsActive && !m.IsDelete && m.IsPrimaryMem)
                .CountAsync();

            return new DashboardFamilyRegistrationsDto
            {
                Labels = allMonths,
                Values = allValues,
                OverallTotal = totalRegistrations
            };
        }
        /*public async Task<DashboardEligibilityDataDto> GetEligibilityChecksAsync(DashboardFilterDto? filter = null)
        {
            var fromDate = filter?.FromDate ?? DateTime.UtcNow.AddMonths(-6);
            var toDate = filter?.ToDate ?? DateTime.UtcNow;

            IQueryable<MemberInsEligibility> query =
                _context.MemberInsEligibility
                    .Where(x =>
                        x.IsActive == true &&
                        x.IsDelete == false &&
                        x.AddDate >= fromDate &&
                        x.AddDate <= toDate
                    );

            // Optional status filter
            if (!string.IsNullOrEmpty(filter?.EligibilityStatus))
            {
                query = query.Where(x => x.EligibilityStatus == filter.EligibilityStatus);
            }

            var monthlyData = await query
                .GroupBy(x => new { x.AddDate.Year, x.AddDate.Month })
                .Select(g => new
                {
                    g.Key.Year,
                    g.Key.Month,
                    Label = new DateTime(g.Key.Year, g.Key.Month, 1).ToString("MMM"),
                    Total = g.Count(),

                    Open = g.Count(x =>
                        x.EligibilityStatus == "New" ||
                        x.EligibilityStatus == "InProgress"
                    ),

                    Closed = g.Count(x =>
                        x.EligibilityStatus == "Completed"
                    )
                })
                .OrderBy(x => x.Year)
                .ThenBy(x => x.Month)
                .ToListAsync();

            // Ensure months with no data still appear in chart
            var labels = new List<string>();
            var total = new List<decimal>();
            var open = new List<decimal>();
            var closed = new List<decimal>();

            var cursor = new DateTime(fromDate.Year, fromDate.Month, 1);
            var end = new DateTime(toDate.Year, toDate.Month, 1);

            while (cursor <= end)
            {
                labels.Add(cursor.ToString("MMM"));

                var row = monthlyData.FirstOrDefault(x =>
                    x.Year == cursor.Year &&
                    x.Month == cursor.Month);

                total.Add(row?.Total ?? 0);
                open.Add(row?.Open ?? 0);
                closed.Add(row?.Closed ?? 0);

                cursor = cursor.AddMonths(1);
            }

            return new DashboardEligibilityDataDto
            {
                Labels = labels,
                Total = total,
                Open = open,
                Closed = closed
            };
        }*/

        public async Task<DashboardEligibilityDataDto> GetEligibilityChecksAsync(DashboardFilterDto? filter = null)
        {
            var fromDate = filter?.FromDate ?? DateTime.UtcNow.AddMonths(-6);
            var toDate = filter?.ToDate ?? DateTime.UtcNow;
            var statusFilter = filter?.EligibilityStatus;

            var sql = @"
                SELECT 
                    YEAR(AddDate) AS Year,
                    MONTH(AddDate) AS Month,
                    EligibilityStatus,
                    COUNT(*) AS Count
                FROM MemberInsEligibility
                WHERE IsActive = 1 
                    AND IsDelete = 0
                    AND AddDate >= @FromDate 
                    AND AddDate <= @ToDate
                    {0}
                GROUP BY YEAR(AddDate), MONTH(AddDate), EligibilityStatus
                ORDER BY Year, Month";

            var statusClause = string.IsNullOrEmpty(statusFilter) ? "" : "AND EligibilityStatus = @Status";
            sql = string.Format(sql, statusClause);

            var parameters = new List<SqlParameter>
            {
                new SqlParameter("@FromDate", fromDate),
                new SqlParameter("@ToDate", toDate)
            };

            if (!string.IsNullOrEmpty(statusFilter))
            {
                parameters.Add(new SqlParameter("@Status", statusFilter));
            }

            var monthlyData = new List<EligibilityDataResult>();
            using (var command = _context.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = sql;
                foreach (var param in parameters)
                {
                    command.Parameters.Add(param);
                }
                _context.Database.OpenConnection();
                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        monthlyData.Add(new EligibilityDataResult
                        {
                            Year = reader.GetInt32(0),
                            Month = reader.GetInt32(1),
                            EligibilityStatus = reader.GetString(2),
                            Count = reader.GetInt32(3)
                        });
                    }
                }
            }

            var grouped = monthlyData
                .GroupBy(m => new { m.Year, m.Month })
                .Select(g => new
                {
                    Year = g.Key.Year,
                    Month = g.Key.Month,
                    Label = new DateTime(g.Key.Year, g.Key.Month, 1).ToString("MMM"),
                    Total = g.Sum(x => x.Count),
                    Open = g.Where(x => x.EligibilityStatus == "New" || x.EligibilityStatus == "InProgress").Sum(x => x.Count),
                    Closed = g.Where(x => x.EligibilityStatus == "Completed").Sum(x => x.Count)
                })
                .OrderBy(x => new DateTime(x.Year, x.Month, 1))
                .ToList();

            var labels = new List<string>();
            var total = new List<decimal>();
            var open = new List<decimal>();
            var closed = new List<decimal>();

            var currentDate = new DateTime(fromDate.Year, fromDate.Month, 1);
            var endDate = new DateTime(toDate.Year, toDate.Month, 1);

            while (currentDate <= endDate)
            {
                var monthLabel = currentDate.ToString("MMM");
                labels.Add(monthLabel);
                var data = grouped.FirstOrDefault(d => d.Label == monthLabel);
                total.Add(data != null ? (decimal)data.Total : 0);
                open.Add(data != null ? (decimal)data.Open : 0);
                closed.Add(data != null ? (decimal)data.Closed : 0);
                currentDate = currentDate.AddMonths(1);
            }

            return new DashboardEligibilityDataDto
            {
                Labels = labels,
                Total = total,
                Open = open,
                Closed = closed
            };
        }

         public async Task<DashboardBillReviewDataDto> GetBillReviewCasesAsync(DashboardFilterDto? filter = null)
        {
            var fromDate = filter?.FromDate ?? DateTime.UtcNow.AddMonths(-6);
            var toDate = filter?.ToDate ?? DateTime.UtcNow;
            var currentMonthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);

            var sql = @"
SELECT 
    YEAR(AddDate) AS Year,
    MONTH(AddDate) AS Month,
    COUNT(*) AS TotalCases,
    SUM(
        CASE 
            WHEN BillReviewReqDate IS NOT NULL 
             AND ReviewedBy IS NULL 
            THEN 1 ELSE 0 
        END
    ) AS InitiateReview,
    SUM(
        CASE 
            WHEN ReviewedBy IS NOT NULL 
             AND BillReviewClosedDate IS NULL 
            THEN 1 ELSE 0 
        END
    ) AS OpenCases,
    SUM(
        CASE 
            WHEN BillReviewClosedDate IS NOT NULL 
            THEN 1 ELSE 0 
        END
    ) AS ClosedCases
FROM MemberLedger
WHERE IsActive = 1 
  AND IsDelete = 0 
  AND IsBillReviewReq = 1
  AND AddDate >= @FromDate 
  AND AddDate <= @ToDate
GROUP BY YEAR(AddDate), MONTH(AddDate)
ORDER BY Year, Month";


            var monthlyData = new List<BillReviewDataResult>();
            using (var command = _context.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = sql;
                command.Parameters.Add(new SqlParameter("@FromDate", fromDate));
                command.Parameters.Add(new SqlParameter("@ToDate", toDate));
                _context.Database.OpenConnection();
                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        monthlyData.Add(new BillReviewDataResult
                        {
                            Year = reader.GetInt32(0),
                            Month = reader.GetInt32(1),
                            TotalCases = reader.GetInt32(2),
                            InitiateReview = reader.GetInt32(3),
                            OpenCases = reader.GetInt32(4),
                            ClosedCases = reader.GetInt32(5)
                        });
                    }
                }
            }

            var groupedData = monthlyData
                .Select(m => new
                {
                    Year = m.Year,
                    Month = m.Month,
                    Label = new DateTime(m.Year, m.Month, 1).ToString("MMM"),
                    TotalCases = m.TotalCases,
                    InitiateReview = m.InitiateReview,
                    OpenCases = m.OpenCases,
                    ClosedCases = m.ClosedCases
                })
                .OrderBy(x => new DateTime(x.Year, x.Month, 1))
                .ToList();

            var labels = new List<string>();
            var totalCases = new List<decimal>();
            var initiateReview = new List<decimal>();
            var openCases = new List<decimal>();
            var closedCases = new List<decimal>();

            var currentDate = new DateTime(fromDate.Year, fromDate.Month, 1);
            var endDate = new DateTime(toDate.Year, toDate.Month, 1);

            while (currentDate <= endDate)
            {
                var monthLabel = currentDate.ToString("MMM");
                labels.Add(monthLabel);
                var data = groupedData.FirstOrDefault(d => d.Label == monthLabel);
                totalCases.Add(data != null ? (decimal)data.TotalCases : 0);
                initiateReview.Add(data != null ? (decimal)data.InitiateReview : 0);
                openCases.Add(data != null ? (decimal)data.OpenCases : 0);
                closedCases.Add(data != null ? (decimal)data.ClosedCases : 0);
                currentDate = currentDate.AddMonths(1);
            }

            var initiateReviewCount = await _context.MemberLedger
                .Where(l => l.IsActive && !l.IsDelete && l.IsBillReviewReq && l.BillReviewReqDate != null && l.ReviewedBy == null)
                .CountAsync();

            var revenueSql = @"
                SELECT SUM(COALESCE(l.MemPaidBRComplexAmt, l.MemPaidBRAmt, d.PatPaidAmt, 0)) AS Revenue
                FROM MemberLedgerDetails d
                INNER JOIN MemberLedger l ON d.MemLedID = l.MemLedID
                WHERE d.IsActive = 1 AND d.IsDelete = 0 AND l.IsBillReviewReq = 1";

            decimal? totalRevenue = null;
            using (var command = _context.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = revenueSql;
                _context.Database.OpenConnection();
                var result = await command.ExecuteScalarAsync();
                totalRevenue = result != null && result != DBNull.Value ? Convert.ToDecimal(result) : 0;
            }

            var revenueThisMonthSql = @"
                SELECT SUM(COALESCE(l.MemPaidBRComplexAmt, l.MemPaidBRAmt, d.PatPaidAmt, 0)) AS Revenue
                FROM MemberLedgerDetails d
                INNER JOIN MemberLedger l ON d.MemLedID = l.MemLedID
                WHERE d.IsActive = 1 AND d.IsDelete = 0 AND l.IsBillReviewReq = 1
                    AND d.AddDate >= @CurrentMonthStart";

            decimal? revenueThisMonth = null;
            using (var command = _context.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = revenueThisMonthSql;
                command.Parameters.Add(new SqlParameter("@CurrentMonthStart", currentMonthStart));
                _context.Database.OpenConnection();
                var result = await command.ExecuteScalarAsync();
                revenueThisMonth = result != null && result != DBNull.Value ? Convert.ToDecimal(result) : 0;
            }

            return new DashboardBillReviewDataDto
            {
                Labels = labels,
                TotalCases = totalCases,
                InitiateReview = initiateReview,
                OpenCases = openCases,
                ClosedCases = closedCases,
                InitiateReviewCount = initiateReviewCount,
                TotalRevenue = totalRevenue ?? 0,
                RevenueThisMonth = revenueThisMonth ?? 0
            };
        }

        public async Task<DashboardComplexCasesDataDto> GetComplexCasesAsync(DashboardFilterDto? filter = null)
        {
            var fromDate = filter?.FromDate ?? DateTime.UtcNow.AddMonths(-6);
            var toDate = filter?.ToDate ?? DateTime.UtcNow;
            var currentMonthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);

            var sql = @"
                SELECT 
                    YEAR(AddDate) AS Year,
                    MONTH(AddDate) AS Month,
                    COUNT(*) AS TotalCases,
                    SUM(CASE WHEN BRComplexReviewerID IS NOT NULL AND BRComplexConCallDateTime IS NULL THEN 1 ELSE 0 END) AS OpenCases,
                    SUM(CASE WHEN BRComplexConCallDateTime IS NOT NULL THEN 1 ELSE 0 END) AS ClosedCases
                FROM MemberLedger
                WHERE IsActive = 1 
                    AND IsDelete = 0 
                    AND IsCaseComplex = 1
                    AND AddDate >= @FromDate 
                    AND AddDate <= @ToDate
                GROUP BY YEAR(AddDate), MONTH(AddDate)
                ORDER BY Year, Month";

            var monthlyData = new List<ComplexCaseDataResult>();
            using (var command = _context.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = sql;
                command.Parameters.Add(new SqlParameter("@FromDate", fromDate));
                command.Parameters.Add(new SqlParameter("@ToDate", toDate));
                _context.Database.OpenConnection();
                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        monthlyData.Add(new ComplexCaseDataResult
                        {
                            Year = reader.GetInt32(0),
                            Month = reader.GetInt32(1),
                            TotalCases = reader.GetInt32(2),
                            OpenCases = reader.GetInt32(3),
                            ClosedCases = reader.GetInt32(4)
                        });
                    }
                }
            }

            var groupedData = monthlyData
                .Select(m => new
                {
                    Year = m.Year,
                    Month = m.Month,
                    Label = new DateTime(m.Year, m.Month, 1).ToString("MMM"),
                    TotalCases = m.TotalCases,
                    OpenCases = m.OpenCases,
                    ClosedCases = m.ClosedCases
                })
                .OrderBy(x => new DateTime(x.Year, x.Month, 1))
                .ToList();

            var labels = new List<string>();
            var totalCases = new List<decimal>();
            var openCases = new List<decimal>();
            var closedCases = new List<decimal>();

            var currentDate = new DateTime(fromDate.Year, fromDate.Month, 1);
            var endDate = new DateTime(toDate.Year, toDate.Month, 1);

            while (currentDate <= endDate)
            {
                var monthLabel = currentDate.ToString("MMM");
                labels.Add(monthLabel);
                var data = groupedData.FirstOrDefault(d => d.Label == monthLabel);
                totalCases.Add(data != null ? (decimal)data.TotalCases : 0); closedCases.Add(data != null ? (decimal)data.ClosedCases : 0);
                currentDate = currentDate.AddMonths(1);
            }

            var revenueSql = @"
                SELECT SUM(COALESCE(l.MemPaidBRComplexAmt, d.PatPaidAmt, 0)) AS Revenue
                FROM MemberLedgerDetails d
                INNER JOIN MemberLedger l ON d.MemLedID = l.MemLedID
                WHERE d.IsActive = 1 AND d.IsDelete = 0 AND l.IsCaseComplex = 1";

            decimal? totalRevenue = null;
            using (var command = _context.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = revenueSql;
                _context.Database.OpenConnection();
                var result = await command.ExecuteScalarAsync();
                totalRevenue = result != null && result != DBNull.Value ? Convert.ToDecimal(result) : 0;
            }

            var revenueThisMonthSql = @"
                SELECT SUM(COALESCE(l.MemPaidBRComplexAmt, d.PatPaidAmt, 0)) AS Revenue
                FROM MemberLedgerDetails d
                INNER JOIN MemberLedger l ON d.MemLedID = l.MemLedID
                WHERE d.IsActive = 1 AND d.IsDelete = 0 AND l.IsCaseComplex = 1
                    AND d.AddDate >= @CurrentMonthStart";

            decimal? revenueThisMonth = null;
            using (var command = _context.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = revenueThisMonthSql;
                command.Parameters.Add(new SqlParameter("@CurrentMonthStart", currentMonthStart));
                _context.Database.OpenConnection();
                var result = await command.ExecuteScalarAsync();
                revenueThisMonth = result != null && result != DBNull.Value ? Convert.ToDecimal(result) : 0;
            }

            return new DashboardComplexCasesDataDto
            {
                Labels = labels,
                TotalCases = totalCases,
                OpenCases = openCases,
                ClosedCases = closedCases,
                TotalRevenue = totalRevenue ?? 0,
                RevenueThisMonth = revenueThisMonth ?? 0
            };
        }

        public async Task<DashboardChartDataDto> GetOverallRevenueAsync(DashboardFilterDto? filter = null)
        {
            // Default to last 6 months for Overall Revenue
            var fromDate = filter?.FromDate ?? DateTime.UtcNow.AddMonths(-6);
            var toDate = filter?.ToDate ?? DateTime.UtcNow;

            var sql = @"
                SELECT 
                    YEAR(d.AddDate) AS Year,
                    MONTH(d.AddDate) AS Month,
                    SUM(COALESCE(l.MemPaidBRComplexAmt, l.MemPaidBRAmt, d.PatPaidAmt, 0)) AS Revenue
                FROM MemberLedgerDetails d
                INNER JOIN MemberLedger l ON d.MemLedID = l.MemLedID
                WHERE d.IsActive = 1 
                    AND d.IsDelete = 0
                    AND d.AddDate >= @FromDate 
                    AND d.AddDate <= @ToDate
                GROUP BY YEAR(d.AddDate), MONTH(d.AddDate)
                ORDER BY Year, Month";

            var monthlyData = new List<RevenueMonthlyResult>();
            using (var command = _context.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = sql;
                command.Parameters.Add(new SqlParameter("@FromDate", fromDate));
                command.Parameters.Add(new SqlParameter("@ToDate", toDate));
                _context.Database.OpenConnection();
                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        monthlyData.Add(new RevenueMonthlyResult
                        {
                            Year = reader.GetInt32(0),
                            Month = reader.GetInt32(1),
                            Revenue = reader.GetDecimal(2)
                        });
                    }
                }
            }

            var groupedData = monthlyData
                .Select(m => new
                {
                    Year = m.Year,
                    Month = m.Month,
                    Label = new DateTime(m.Year, m.Month, 1).ToString("MMM yy"),
                    Revenue = m.Revenue
                })
                .OrderBy(x => new DateTime(x.Year, x.Month, 1))
                .ToList();

            var labels = new List<string>();
            var values = new List<decimal>();

            var currentDate = new DateTime(fromDate.Year, fromDate.Month, 1);
            var endDate = new DateTime(toDate.Year, toDate.Month, 1);

            while (currentDate <= endDate)
            {
                var monthLabel = currentDate.ToString("MMM yy");
                labels.Add(monthLabel);
                // Match by both Year and Month to avoid duplicates
                var data = groupedData.FirstOrDefault(d => d.Year == currentDate.Year && d.Month == currentDate.Month);
                values.Add(data != null ? (decimal)data.Revenue : 0);
                currentDate = currentDate.AddMonths(1);
            }

            return new DashboardChartDataDto
            {
                Labels = labels,
                Values = values
            };
        }

        // Change the access modifier of the MonthlyDataResult class from private to public
        public class MonthlyDataResult
        {
            public int Year { get; set; }
            public int Month { get; set; }
            public int Value { get; set; }
        }

        public class EligibilityDataResult
        {
            public int Year { get; set; }
            public int Month { get; set; }
            public string EligibilityStatus { get; set; } = string.Empty;
            public int Count { get; set; }
        }

        public class BillReviewDataResult
        {
            public int Year { get; set; }
            public int Month { get; set; }
            public int TotalCases { get; set; }
            public int InitiateReview { get; set; }
            public int OpenCases { get; set; }
            public int ClosedCases { get; set; }
        }

        public class ComplexCaseDataResult
        {
            public int Year { get; set; }
            public int Month { get; set; }
            public int TotalCases { get; set; }
            public int OpenCases { get; set; }
            public int ClosedCases { get; set; }
        }

        public class RevenueResult
        {
            public decimal? Revenue { get; set; }
        }

        public class RevenueMonthlyResult
        {
            public int Year { get; set; }
            public int Month { get; set; }
            public decimal Revenue { get; set; }
        }
    }

}