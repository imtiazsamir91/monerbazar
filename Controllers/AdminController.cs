using System.Security.Cryptography;
using System.Text;
using ARATDAR.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Oracle.ManagedDataAccess.Client;

namespace ARATDAR.Controllers
{
    public class AdminController : Controller
    {
        private readonly string _connectionString;

        public AdminController(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("OracleDbContext")
                ?? throw new InvalidOperationException("OracleDbContext connection string is missing.");
        }

        private bool IsSuperAdmin()
        {
            var userId = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode");
            return !string.IsNullOrWhiteSpace(userId) && roleCode == "ADMIN";
        }

        private IActionResult? DenyIfNotAdmin()
        {
            if (string.IsNullOrWhiteSpace(HttpContext.Session.GetString("UserId")))
            {
                return RedirectToAction("Login", "Account", new { role = "ADMIN" });
            }

            if (HttpContext.Session.GetString("RoleCode") != "ADMIN")
            {
                TempData["ErrorMessage"] = "শুধুমাত্র Super Admin এই পেজে প্রবেশ করতে পারবেন।";
                return RedirectToAction("Index", "Home");
            }

            return null;
        }

        [HttpGet]
        public async Task<IActionResult> Users()
        {
            var denied = DenyIfNotAdmin();
            if (denied != null) return denied;

            var vm = await BuildUsersPageViewModelAsync(new CreateStaffUserViewModel());
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateUser(CreateStaffUserViewModel model)
        {
            var denied = DenyIfNotAdmin();
            if (denied != null) return denied;

            if (!ModelState.IsValid)
            {
                TempData["ErrorMessage"] = "ফর্মের তথ্যগুলো সঠিকভাবে পূরণ করুন।";
                var invalidVm = await BuildUsersPageViewModelAsync(model);
                return View("Users", invalidVm);
            }

            string normalizedEmail = model.Email.Trim().ToLowerInvariant();
            string normalizedPhone = model.Phone.Trim();
            string passwordHash = HashPassword(model.Password);

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            // ইমেইল বা ফোন আগে থেকেই আছে কি না চেক
            using (var checkCmd = conn.CreateCommand())
            {
                checkCmd.BindByName = true;
                checkCmd.CommandText = @"
                    SELECT COUNT(1)
                    FROM SAMIR.USERS
                    WHERE LOWER(EMAIL) = :p_email OR PHONE = :p_phone";
                checkCmd.Parameters.Add(new OracleParameter("p_email", normalizedEmail));
                checkCmd.Parameters.Add(new OracleParameter("p_phone", normalizedPhone));

                int exists = Convert.ToInt32(await checkCmd.ExecuteScalarAsync());
                if (exists > 0)
                {
                    TempData["ErrorMessage"] = "এই ইমেইল বা মোবাইল নম্বর দিয়ে ইতিমধ্যে অ্যাকাউন্ট রয়েছে।";
                    var dupVm = await BuildUsersPageViewModelAsync(model);
                    return View("Users", dupVm);
                }
            }

            // নির্বাচিত RoleId বৈধ কি না যাচাই
            string selectedRoleCode;
            using (var roleCheckCmd = conn.CreateCommand())
            {
                roleCheckCmd.BindByName = true;
                roleCheckCmd.CommandText = "SELECT CODE FROM SAMIR.ROLES WHERE ID = :p_role_id";
                roleCheckCmd.Parameters.Add(new OracleParameter("p_role_id", model.RoleId));
                var roleObj = await roleCheckCmd.ExecuteScalarAsync();
                if (roleObj == null || roleObj == DBNull.Value)
                {
                    TempData["ErrorMessage"] = "নির্বাচিত রোলটি ডাটাবেসে পাওয়া যায়নি।";
                    var roleErrVm = await BuildUsersPageViewModelAsync(model);
                    return View("Users", roleErrVm);
                }
                selectedRoleCode = roleObj.ToString() ?? "STAFF";
            }

            // নতুন Admin / Staff / User ইনসার্ট (TRIGGER USERS_BI_TRG অটো ID বসাবে)
            using (var insertCmd = conn.CreateCommand())
            {
                insertCmd.BindByName = true;
                insertCmd.CommandText = @"
                    INSERT INTO SAMIR.USERS
                    (
                        NAME_BN, NAME_EN, EMAIL, PHONE, PASSWORD_HASH,
                        ROLE_ID, AREA_ID, IS_AUTHORIZED, IS_BLOCKED,
                        IS_EMAIL_VERIFIED, POINTS
                    )
                    VALUES
                    (
                        :p_name_bn, :p_name_en, :p_email, :p_phone, :p_pass_hash,
                        :p_role_id, :p_area_id, 1, 0,
                        1, 0
                    )";

                insertCmd.Parameters.Add(new OracleParameter("p_name_bn", string.IsNullOrWhiteSpace(model.NameBn) ? DBNull.Value : model.NameBn.Trim()));
                insertCmd.Parameters.Add(new OracleParameter("p_name_en", model.NameEn.Trim()));
                insertCmd.Parameters.Add(new OracleParameter("p_email", normalizedEmail));
                insertCmd.Parameters.Add(new OracleParameter("p_phone", normalizedPhone));
                insertCmd.Parameters.Add(new OracleParameter("p_pass_hash", passwordHash));
                insertCmd.Parameters.Add(new OracleParameter("p_role_id", model.RoleId));
                insertCmd.Parameters.Add(new OracleParameter("p_area_id", model.AreaId));

                await insertCmd.ExecuteNonQueryAsync();
            }

            TempData["SuccessMessage"] = $"নতুন {selectedRoleCode} অ্যাকাউন্ট ({model.NameEn.Trim()}) সফলভাবে তৈরি হয়েছে।";
            return RedirectToAction(nameof(Users));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignRole(long userId, int roleId)
        {
            var denied = DenyIfNotAdmin();
            if (denied != null) return denied;

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            string roleCode;
            using (var roleCmd = conn.CreateCommand())
            {
                roleCmd.BindByName = true;
                roleCmd.CommandText = "SELECT CODE FROM SAMIR.ROLES WHERE ID = :p_role_id";
                roleCmd.Parameters.Add(new OracleParameter("p_role_id", roleId));
                var obj = await roleCmd.ExecuteScalarAsync();
                if (obj == null || obj == DBNull.Value)
                {
                    TempData["ErrorMessage"] = "সঠিক রোল পাওয়া যায়নি।";
                    return RedirectToAction(nameof(Users));
                }
                roleCode = obj.ToString() ?? "";
            }

            using (var updateCmd = conn.CreateCommand())
            {
                updateCmd.BindByName = true;
                updateCmd.CommandText = @"
                    UPDATE SAMIR.USERS
                    SET ROLE_ID = :p_role_id,
                        IS_AUTHORIZED = 1
                    WHERE ID = :p_user_id";
                updateCmd.Parameters.Add(new OracleParameter("p_role_id", roleId));
                updateCmd.Parameters.Add(new OracleParameter("p_user_id", userId));
                await updateCmd.ExecuteNonQueryAsync();
            }

            // বর্তমান লগইন করা ইউজারের রোল পরিবর্তন হলে সেশনও আপডেট করুন
            var currentUserId = HttpContext.Session.GetString("UserId");
            if (!string.IsNullOrWhiteSpace(currentUserId) && currentUserId == userId.ToString())
            {
                HttpContext.Session.SetString("RoleCode", roleCode);
                HttpContext.Session.SetString("RoleMode", (roleCode == "ADMIN" || roleCode == "STAFF") ? "STAFF" : "BUYER");
            }

            TempData["SuccessMessage"] = $"ইউজারের রোল সফলভাবে '{roleCode}' হিসেবে আপডেট করা হয়েছে।";
            return RedirectToAction(nameof(Users));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleBlock(long userId)
        {
            var denied = DenyIfNotAdmin();
            if (denied != null) return denied;

            var currentUserId = HttpContext.Session.GetString("UserId");
            if (!string.IsNullOrWhiteSpace(currentUserId) && currentUserId == userId.ToString())
            {
                TempData["ErrorMessage"] = "আপনি নিজের অ্যাকাউন্ট ব্লক করতে পারবেন না।";
                return RedirectToAction(nameof(Users));
            }

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            using var cmd = conn.CreateCommand();
            cmd.BindByName = true;
            cmd.CommandText = @"
                UPDATE SAMIR.USERS
                SET IS_BLOCKED = CASE WHEN NVL(IS_BLOCKED, 0) = 1 THEN 0 ELSE 1 END
                WHERE ID = :p_user_id";
            cmd.Parameters.Add(new OracleParameter("p_user_id", userId));
            await cmd.ExecuteNonQueryAsync();

            TempData["SuccessMessage"] = "ইউজারের ব্লক স্ট্যাটাস পরিবর্তন করা হয়েছে।";
            return RedirectToAction(nameof(Users));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleAuthorize(long userId)
        {
            var denied = DenyIfNotAdmin();
            if (denied != null) return denied;

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            using var cmd = conn.CreateCommand();
            cmd.BindByName = true;
            cmd.CommandText = @"
                UPDATE SAMIR.USERS
                SET IS_AUTHORIZED = CASE WHEN NVL(IS_AUTHORIZED, 0) = 1 THEN 0 ELSE 1 END
                WHERE ID = :p_user_id";
            cmd.Parameters.Add(new OracleParameter("p_user_id", userId));
            await cmd.ExecuteNonQueryAsync();

            TempData["SuccessMessage"] = "ইউজারের অনুমোদন (Authorize) স্ট্যাটাস আপডেট করা হয়েছে।";
            return RedirectToAction(nameof(Users));
        }

        private async Task<AdminUsersPageViewModel> BuildUsersPageViewModelAsync(CreateStaffUserViewModel formModel)
        {
            var roles = new List<SelectListItem>();
            var areas = new List<SelectListItem>();
            var users = new List<AdminUserRowViewModel>();

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            // Roles লোড করুন
            using (var roleCmd = conn.CreateCommand())
            {
                roleCmd.CommandText = "SELECT ID, CODE, NAME_BN, NAME_EN FROM SAMIR.ROLES ORDER BY ID";
                using var reader = await roleCmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    int id = Convert.ToInt32(reader["ID"]);
                    string code = reader["CODE"]?.ToString() ?? "";
                    string nameBn = reader["NAME_BN"] == DBNull.Value ? "" : reader["NAME_BN"]?.ToString() ?? "";
                    string nameEn = reader["NAME_EN"]?.ToString() ?? code;
                    string label = string.IsNullOrWhiteSpace(nameBn) ? $"{code} ({nameEn})" : $"{nameBn} — {code}";

                    roles.Add(new SelectListItem
                    {
                        Value = id.ToString(),
                        Text = label
                    });
                }
            }

            // Areas লোড করুন
            using (var areaCmd = conn.CreateCommand())
            {
                areaCmd.CommandText = @"
                    SELECT ID, NAME_BN, NAME_EN, IS_INSIDE_DHAKA
                    FROM SAMIR.AREAS
                    ORDER BY IS_INSIDE_DHAKA DESC, NAME_EN ASC";
                using var reader = await areaCmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    string id = reader["ID"]?.ToString() ?? "";
                    string nameBn = reader["NAME_BN"] == DBNull.Value ? "" : reader["NAME_BN"]?.ToString() ?? "";
                    string nameEn = reader["NAME_EN"]?.ToString() ?? "";
                    string label = string.IsNullOrWhiteSpace(nameBn) ? nameEn : $"{nameBn} ({nameEn})";

                    areas.Add(new SelectListItem
                    {
                        Value = id,
                        Text = label
                    });
                }
            }

            // Users তালিকা লোড করুন
            using (var userCmd = conn.CreateCommand())
            {
                userCmd.CommandText = @"
                    SELECT U.ID, U.NAME_EN, U.NAME_BN, U.EMAIL, U.PHONE,
                           U.ROLE_ID, R.CODE AS ROLE_CODE, NVL(R.NAME_BN, R.NAME_EN) AS ROLE_NAME,
                           NVL(A.NAME_BN, A.NAME_EN) AS AREA_NAME,
                           NVL(U.IS_AUTHORIZED, 0) AS IS_AUTHORIZED,
                           NVL(U.IS_BLOCKED, 0) AS IS_BLOCKED,
                           NVL(U.IS_EMAIL_VERIFIED, 0) AS IS_EMAIL_VERIFIED
                    FROM SAMIR.USERS U
                    INNER JOIN SAMIR.ROLES R ON U.ROLE_ID = R.ID
                    LEFT JOIN SAMIR.AREAS A ON U.AREA_ID = A.ID
                    ORDER BY U.ID DESC";

                using var reader = await userCmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    users.Add(new AdminUserRowViewModel
                    {
                        Id = Convert.ToInt64(reader["ID"]),
                        NameEn = reader["NAME_EN"]?.ToString() ?? "",
                        NameBn = reader["NAME_BN"] == DBNull.Value ? null : reader["NAME_BN"]?.ToString(),
                        Email = reader["EMAIL"] == DBNull.Value ? null : reader["EMAIL"]?.ToString(),
                        Phone = reader["PHONE"]?.ToString() ?? "",
                        RoleId = Convert.ToInt32(reader["ROLE_ID"]),
                        RoleCode = reader["ROLE_CODE"]?.ToString() ?? "BUYER",
                        RoleName = reader["ROLE_NAME"]?.ToString() ?? "",
                        AreaName = reader["AREA_NAME"] == DBNull.Value ? "—" : reader["AREA_NAME"]?.ToString(),
                        IsAuthorized = Convert.ToInt32(reader["IS_AUTHORIZED"]),
                        IsBlocked = Convert.ToInt32(reader["IS_BLOCKED"]),
                        IsEmailVerified = Convert.ToInt32(reader["IS_EMAIL_VERIFIED"])
                    });
                }
            }

            // ডিফল্ট হিসেবে STAFF বা প্রথম নন-BUYER রোল সিলেক্ট করে দিন
            if (formModel.RoleId == 0 && roles.Count > 0)
            {
                var staffItem = roles.FirstOrDefault(r => r.Text.Contains("STAFF", StringComparison.OrdinalIgnoreCase));
                formModel.RoleId = int.TryParse(staffItem?.Value ?? roles.First().Value, out int defRole) ? defRole : 0;
            }

            if (formModel.AreaId == 0 && areas.Count > 0 && int.TryParse(areas.First().Value, out int defArea))
            {
                formModel.AreaId = defArea;
            }

            formModel.Roles = roles;
            formModel.Areas = areas;

            return new AdminUsersPageViewModel
            {
                NewUser = formModel,
                Users = users,
                Roles = roles
            };
        }

        private static string HashPassword(string password)
        {
            byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(password));
            return Convert.ToHexString(bytes);
        }
        [HttpGet]
        public async Task<IActionResult> Dashboard(string? previewRole, DateTime? from, DateTime? to)
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode") ?? "";

            if (string.IsNullOrWhiteSpace(userIdStr))
            {
                return RedirectToAction("Login", "Account", new { role = "ADMIN" });
            }

            if (roleCode != "ADMIN" && roleCode != "STAFF")
            {
                TempData["ErrorMessage"] = "অ্যাডমিন ড্যাশবোর্ডে প্রবেশের অনুমতি নেই।";
                return RedirectToAction("Index", "Home");
            }

            long userId = long.Parse(userIdStr);
            string activePreviewRole = string.IsNullOrWhiteSpace(previewRole) ? roleCode : previewRole.ToUpperInvariant();

            var vm = new AdminDashboardViewModel
            {
                SelectedPreviewRole = activePreviewRole,
                FromDate = from,
                ToDate = to,
                RoleCapabilityNote = activePreviewRole switch
                {
                    "ADMIN" => "All reports, policy, user block/authorize, backup",
                    "STAFF" => "Order processing, product stock update, customer support",
                    _ => "Browse catalog, place orders, track delivery"
                },
                Credential = new AdminCredentialViewModel
                {
                    Id = userId,
                    RoleCode = roleCode,
                    RoleMode = HttpContext.Session.GetString("RoleMode") ?? "STAFF"
                }
            };

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            // ১. লগইন করা অ্যাডমিন/স্টাফের ক্রেডেনশিয়াল (SAMIR.USERS + ROLES + AREAS)
            using (var credCmd = conn.CreateCommand())
            {
                credCmd.BindByName = true;
                credCmd.CommandText = @"
            SELECT U.ID, U.NAME_EN, U.NAME_BN, U.EMAIL, U.PHONE,
                   R.CODE AS ROLE_CODE, NVL(R.NAME_BN, R.NAME_EN) AS ROLE_NAME,
                   NVL(A.NAME_EN, A.NAME_BN) AS AREA_NAME,
                   NVL(U.IS_AUTHORIZED, 0) AS IS_AUTHORIZED,
                   NVL(U.IS_EMAIL_VERIFIED, 0) AS IS_EMAIL_VERIFIED
            FROM SAMIR.USERS U
            INNER JOIN SAMIR.ROLES R ON U.ROLE_ID = R.ID
            LEFT JOIN SAMIR.AREAS A ON U.AREA_ID = A.ID
            WHERE U.ID = :p_id";
                credCmd.Parameters.Add(new OracleParameter("p_id", userId));

                using var reader = await credCmd.ExecuteReaderAsync();
                if (await reader.ReadAsync())
                {
                    vm.Credential.NameEn = reader["NAME_EN"]?.ToString() ?? "";
                    vm.Credential.NameBn = reader["NAME_BN"] == DBNull.Value ? null : reader["NAME_BN"]?.ToString();
                    vm.Credential.Email = reader["EMAIL"] == DBNull.Value ? null : reader["EMAIL"]?.ToString();
                    vm.Credential.Phone = reader["PHONE"]?.ToString() ?? "";
                    vm.Credential.RoleCode = reader["ROLE_CODE"]?.ToString() ?? roleCode;
                    vm.Credential.RoleName = reader["ROLE_NAME"]?.ToString() ?? "";
                    vm.Credential.AreaName = reader["AREA_NAME"] == DBNull.Value ? "—" : reader["AREA_NAME"]?.ToString();
                    vm.Credential.IsAuthorized = Convert.ToInt32(reader["IS_AUTHORIZED"]);
                    vm.Credential.IsEmailVerified = Convert.ToInt32(reader["IS_EMAIL_VERIFIED"]);
                }
            }

            // ২. ডাটাবেস থেকে রিয়েল ইউজার স্ট্যাটস
            using (var statsCmd = conn.CreateCommand())
            {
                statsCmd.CommandText = @"
            SELECT
                COUNT(*) AS TOTAL_USERS,
                SUM(CASE WHEN R.CODE = 'ADMIN' THEN 1 ELSE 0 END) AS ADMIN_CNT,
                SUM(CASE WHEN R.CODE = 'STAFF' THEN 1 ELSE 0 END) AS STAFF_CNT,
                SUM(CASE WHEN R.CODE = 'BUYER' THEN 1 ELSE 0 END) AS BUYER_CNT
            FROM SAMIR.USERS U
            INNER JOIN SAMIR.ROLES R ON U.ROLE_ID = R.ID";

                using var sReader = await statsCmd.ExecuteReaderAsync();
                if (await sReader.ReadAsync())
                {
                    vm.TotalUsers = sReader["TOTAL_USERS"] == DBNull.Value ? 0 : Convert.ToInt32(sReader["TOTAL_USERS"]);
                    vm.AdminCount = sReader["ADMIN_CNT"] == DBNull.Value ? 0 : Convert.ToInt32(sReader["ADMIN_CNT"]);
                    vm.StaffCount = sReader["STAFF_CNT"] == DBNull.Value ? 0 : Convert.ToInt32(sReader["STAFF_CNT"]);
                    vm.BuyerCount = sReader["BUYER_CNT"] == DBNull.Value ? 0 : Convert.ToInt32(sReader["BUYER_CNT"]);
                }
            }

            vm.CustomersCount = vm.BuyerCount;

            // ৩. ডাটাবেসে ORDERS টেবিল থাকলে রিয়েল অর্ডার ও রেভিনিউ আনুন (কলাম: TOTAL)
            bool hasOrdersTable = await TableExistsAsync(conn, "SAMIR", "ORDERS");
            if (hasOrdersTable)
            {
                using (var ordSummaryCmd = conn.CreateCommand())
                {
                    ordSummaryCmd.CommandText = @"
                SELECT COUNT(*) AS TOTAL_ORDERS, NVL(SUM(TOTAL), 0) AS REVENUE
                FROM SAMIR.ORDERS";

                    using var oReader = await ordSummaryCmd.ExecuteReaderAsync();
                    if (await oReader.ReadAsync())
                    {
                        vm.TotalOrders = oReader["TOTAL_ORDERS"] == DBNull.Value ? 0 : Convert.ToInt32(oReader["TOTAL_ORDERS"]);
                        vm.Revenue = oReader["REVENUE"] == DBNull.Value ? 0m : Convert.ToDecimal(oReader["REVENUE"]);
                    }
                }

                // Sales ও Orders সিরিজ (SAMIR.ORDERS থেকে ID অনুযায়ী)
                using (var dailyCmd = conn.CreateCommand())
                {
                    dailyCmd.CommandText = @"
                SELECT TO_CHAR(ID) AS DAY_LBL,
                       NVL(TOTAL, 0) AS DAY_SALES,
                       1 AS DAY_ORDERS
                FROM SAMIR.ORDERS
                ORDER BY ID ASC";

                    var salesRows = new List<(string lbl, decimal sales, int cnt)>();
                    using var dReader = await dailyCmd.ExecuteReaderAsync();
                    while (await dReader.ReadAsync())
                    {
                        salesRows.Add((
                            dReader["DAY_LBL"]?.ToString() ?? "",
                            dReader["DAY_SALES"] == DBNull.Value ? 0m : Convert.ToDecimal(dReader["DAY_SALES"]),
                            dReader["DAY_ORDERS"] == DBNull.Value ? 0 : Convert.ToInt32(dReader["DAY_ORDERS"])
                        ));
                    }

                    decimal maxSales = salesRows.Count > 0 ? salesRows.Max(x => x.sales) : 0m;
                    int maxOrds = salesRows.Count > 0 ? salesRows.Max(x => x.cnt) : 0;

                    vm.SalesPerDay = salesRows.Select(x => new DailyMetricPoint
                    {
                        DayLabel = x.lbl,
                        Value = x.sales,
                        HeightPercent = maxSales > 0 && x.sales > 0 ? Math.Max(6, (int)Math.Round((x.sales / maxSales) * 100)) : 0
                    }).ToList();

                    vm.OrdersPerDay = salesRows.Select(x => new DailyMetricPoint
                    {
                        DayLabel = x.lbl,
                        Value = x.cnt,
                        HeightPercent = maxOrds > 0 && x.cnt > 0 ? Math.Max(6, (int)Math.Round(((decimal)x.cnt / maxOrds) * 100)) : 0
                    }).ToList();
                }

                // Orders by area (SAMIR.AREAS + SAMIR.ORDERS)
                using (var areaOrdCmd = conn.CreateCommand())
                {
                    areaOrdCmd.CommandText = @"
                SELECT NVL(A.NAME_EN, A.NAME_BN) AS AREA_NAME,
                       COUNT(O.ID) AS ORD_CNT
                FROM SAMIR.AREAS A
                LEFT JOIN SAMIR.ORDERS O ON O.AREA_ID = A.ID
                GROUP BY A.ID, A.NAME_EN, A.NAME_BN
                ORDER BY ORD_CNT DESC, AREA_NAME ASC";

                    var rawAreas = new List<(string name, int cnt)>();
                    using var aReader = await areaOrdCmd.ExecuteReaderAsync();
                    while (await aReader.ReadAsync())
                    {
                        rawAreas.Add((
                            aReader["AREA_NAME"]?.ToString() ?? "",
                            aReader["ORD_CNT"] == DBNull.Value ? 0 : Convert.ToInt32(aReader["ORD_CNT"])
                        ));
                    }

                    int maxArea = rawAreas.Count > 0 ? rawAreas.Max(x => x.cnt) : 0;
                    vm.OrdersByArea = rawAreas.Select(x => new HorizontalBarMetric
                    {
                        Label = x.name,
                        Count = x.cnt,
                        WidthPercent = maxArea > 0 && x.cnt > 0 ? Math.Max(8, (int)Math.Round(((decimal)x.cnt / maxArea) * 100)) : 0
                    }).ToList();
                }

                // Who ordered (SAMIR.ORDERS + SAMIR.USERS + SAMIR.AREAS)
                using (var whoCmd = conn.CreateCommand())
                {
                    whoCmd.CommandText = @"
                SELECT NVL(U.NAME_EN, U.NAME_BN) AS CUST_NAME,
                       NVL(U.IS_EMAIL_VERIFIED, 0) AS VERIFIED,
                       NVL(A.NAME_EN, A.NAME_BN) AS AREA_NAME,
                       COUNT(O.ID) AS ORD_CNT,
                       NVL(SUM(O.TOTAL), 0) AS TOT_AMT
                FROM SAMIR.ORDERS O
                INNER JOIN SAMIR.USERS U ON O.USER_ID = U.ID
                LEFT JOIN SAMIR.AREAS A ON NVL(O.AREA_ID, U.AREA_ID) = A.ID
                GROUP BY U.ID, U.NAME_EN, U.NAME_BN, U.IS_EMAIL_VERIFIED, A.NAME_EN, A.NAME_BN
                ORDER BY TOT_AMT DESC";

                    using var wReader = await whoCmd.ExecuteReaderAsync();
                    while (await wReader.ReadAsync())
                    {
                        vm.WhoOrdered.Add(new WhoOrderedRow
                        {
                            CustomerName = wReader["CUST_NAME"]?.ToString() ?? "",
                            IsVerified = Convert.ToInt32(wReader["VERIFIED"]) == 1,
                            Area = wReader["AREA_NAME"] == DBNull.Value ? "—" : wReader["AREA_NAME"]?.ToString() ?? "—",
                            OrdersCount = wReader["ORD_CNT"] == DBNull.Value ? 0 : Convert.ToInt32(wReader["ORD_CNT"]),
                            TotalAmount = wReader["TOT_AMT"] == DBNull.Value ? 0m : Convert.ToDecimal(wReader["TOT_AMT"])
                        });
                    }
                }
            }
            else
            {
                using var areaOnlyCmd = conn.CreateCommand();
                areaOnlyCmd.CommandText = @"
            SELECT NVL(A.NAME_EN, A.NAME_BN) AS AREA_NAME,
                   COUNT(U.ID) AS USER_CNT
            FROM SAMIR.AREAS A
            LEFT JOIN SAMIR.USERS U ON U.AREA_ID = A.ID
            GROUP BY A.ID, A.NAME_EN, A.NAME_BN
            ORDER BY USER_CNT DESC, AREA_NAME ASC";

                var rawAreas = new List<(string name, int cnt)>();
                using var aReader = await areaOnlyCmd.ExecuteReaderAsync();
                while (await aReader.ReadAsync())
                {
                    rawAreas.Add((
                        aReader["AREA_NAME"]?.ToString() ?? "",
                        aReader["USER_CNT"] == DBNull.Value ? 0 : Convert.ToInt32(aReader["USER_CNT"])
                    ));
                }

                int maxArea = rawAreas.Count > 0 ? rawAreas.Max(x => x.cnt) : 0;
                vm.OrdersByArea = rawAreas.Select(x => new HorizontalBarMetric
                {
                    Label = x.name,
                    Count = x.cnt,
                    WidthPercent = maxArea > 0 && x.cnt > 0 ? (int)Math.Round(((decimal)x.cnt / maxArea) * 100) : 0
                }).ToList();
            }

            // ৪. ডাটাবেসে PRODUCTS টেবিল থাকলে Most clicked ও Most ordered আনুন (Oracle 11g ROWNUM)
            if (await TableExistsAsync(conn, "SAMIR", "PRODUCTS"))
            {
                if (await ColumnExistsAsync(conn, "SAMIR", "PRODUCTS", "CLICK_COUNT"))
                {
                    using var clickCmd = conn.CreateCommand();
                    clickCmd.CommandText = @"
                SELECT NAME_EN, CLICK_COUNT
                FROM (
                    SELECT NVL(NAME_EN, NAME_BN) AS NAME_EN, NVL(CLICK_COUNT, 0) AS CLICK_COUNT
                    FROM SAMIR.PRODUCTS
                    ORDER BY NVL(CLICK_COUNT, 0) DESC
                )
                WHERE ROWNUM <= 5";

                    var clicks = new List<(string name, int cnt)>();
                    using var cReader = await clickCmd.ExecuteReaderAsync();
                    while (await cReader.ReadAsync())
                    {
                        clicks.Add((
                            cReader["NAME_EN"]?.ToString() ?? "",
                            cReader["CLICK_COUNT"] == DBNull.Value ? 0 : Convert.ToInt32(cReader["CLICK_COUNT"])
                        ));
                    }

                    int maxClick = clicks.Count > 0 ? clicks.Max(x => x.cnt) : 0;
                    vm.MostClicked = clicks.Select(x => new HorizontalBarMetric
                    {
                        Label = x.name,
                        Count = x.cnt,
                        WidthPercent = maxClick > 0 ? (int)Math.Round(((decimal)x.cnt / maxClick) * 100) : 0
                    }).ToList();
                }

                if (await ColumnExistsAsync(conn, "SAMIR", "PRODUCTS", "ORDER_COUNT"))
                {
                    using var ordProdCmd = conn.CreateCommand();
                    ordProdCmd.CommandText = @"
                SELECT NAME_EN, ORDER_COUNT
                FROM (
                    SELECT NVL(NAME_EN, NAME_BN) AS NAME_EN, NVL(ORDER_COUNT, 0) AS ORDER_COUNT
                    FROM SAMIR.PRODUCTS
                    ORDER BY NVL(ORDER_COUNT, 0) DESC
                )
                WHERE ROWNUM <= 5";

                    var prods = new List<(string name, int cnt)>();
                    using var pReader = await ordProdCmd.ExecuteReaderAsync();
                    while (await pReader.ReadAsync())
                    {
                        prods.Add((
                            pReader["NAME_EN"]?.ToString() ?? "",
                            pReader["ORDER_COUNT"] == DBNull.Value ? 0 : Convert.ToInt32(pReader["ORDER_COUNT"])
                        ));
                    }

                    int maxProd = prods.Count > 0 ? prods.Max(x => x.cnt) : 0;
                    vm.MostOrdered = prods.Select(x => new HorizontalBarMetric
                    {
                        Label = x.name,
                        Count = x.cnt,
                        WidthPercent = maxProd > 0 ? (int)Math.Round(((decimal)x.cnt / maxProd) * 100) : 0
                    }).ToList();
                }
            }

            // ৫. SAMIR.COUPONS লোড করুন
            if (await TableExistsAsync(conn, "SAMIR", "COUPONS"))
            {
                using var coupCmd = conn.CreateCommand();
                coupCmd.CommandText = @"
            SELECT ID, CODE, PERCENT, MIN_ORDER, NVL(IS_ACTIVE, 0) AS IS_ACTIVE
            FROM SAMIR.COUPONS
            ORDER BY ID DESC";

                using var cpReader = await coupCmd.ExecuteReaderAsync();
                while (await cpReader.ReadAsync())
                {
                    vm.Coupons.Add(new CouponItemViewModel
                    {
                        Id = Convert.ToInt64(cpReader["ID"]),
                        Code = cpReader["CODE"]?.ToString() ?? "",
                        Percent = cpReader["PERCENT"] == DBNull.Value ? 0m : Convert.ToDecimal(cpReader["PERCENT"]),
                        MinOrder = cpReader["MIN_ORDER"] == DBNull.Value ? 0m : Convert.ToDecimal(cpReader["MIN_ORDER"]),
                        IsActive = Convert.ToInt32(cpReader["IS_ACTIVE"])
                    });
                }
            }

            // ৬. SAMIR.SUPPORT_TICKETS লোড করুন
            if (await TableExistsAsync(conn, "SAMIR", "SUPPORT_TICKETS"))
            {
                using var tktCmd = conn.CreateCommand();
                tktCmd.CommandText = @"
            SELECT T.ID, T.USER_ID, NVL(U.NAME_EN, U.NAME_BN) AS USER_NAME,
                   T.SUBJECT, NVL(T.IS_OPEN, 0) AS IS_OPEN
            FROM SAMIR.SUPPORT_TICKETS T
            LEFT JOIN SAMIR.USERS U ON T.USER_ID = U.ID
            ORDER BY T.ID DESC";

                using var tkReader = await tktCmd.ExecuteReaderAsync();
                while (await tkReader.ReadAsync())
                {
                    vm.SupportTickets.Add(new SupportTicketItemViewModel
                    {
                        Id = Convert.ToInt64(tkReader["ID"]),
                        UserId = Convert.ToInt64(tkReader["USER_ID"]),
                        UserName = tkReader["USER_NAME"] == DBNull.Value ? $"User #{tkReader["USER_ID"]}" : tkReader["USER_NAME"]?.ToString() ?? "",
                        Subject = tkReader["SUBJECT"]?.ToString() ?? "",
                        IsOpen = Convert.ToInt32(tkReader["IS_OPEN"])
                    });
                }
            }

            return View(vm);
        }

        private static async Task<bool> TableExistsAsync(OracleConnection conn, string owner, string tableName)
        {
            using var cmd = conn.CreateCommand();
            cmd.BindByName = true;
            cmd.CommandText = @"
        SELECT COUNT(1)
        FROM ALL_TABLES
        WHERE OWNER = :p_owner AND TABLE_NAME = :p_table";
            cmd.Parameters.Add(new OracleParameter("p_owner", owner.ToUpperInvariant()));
            cmd.Parameters.Add(new OracleParameter("p_table", tableName.ToUpperInvariant()));
            int cnt = Convert.ToInt32(await cmd.ExecuteScalarAsync());
            return cnt > 0;
        }

        private static async Task<bool> ColumnExistsAsync(OracleConnection conn, string owner, string tableName, string columnName)
        {
            using var cmd = conn.CreateCommand();
            cmd.BindByName = true;
            cmd.CommandText = @"
        SELECT COUNT(1)
        FROM ALL_TAB_COLUMNS
        WHERE OWNER = :p_owner
          AND TABLE_NAME = :p_table
          AND COLUMN_NAME = :p_col";
            cmd.Parameters.Add(new OracleParameter("p_owner", owner.ToUpperInvariant()));
            cmd.Parameters.Add(new OracleParameter("p_table", tableName.ToUpperInvariant()));
            cmd.Parameters.Add(new OracleParameter("p_col", columnName.ToUpperInvariant()));
            int cnt = Convert.ToInt32(await cmd.ExecuteScalarAsync());
            return cnt > 0;
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateCoupon(string code, decimal percent, decimal minOrder)
        {
            var denied = DenyIfNotAdmin();
            if (denied != null) return denied;

            if (string.IsNullOrWhiteSpace(code) || percent < 0 || percent > 100)
            {
                TempData["ErrorMessage"] = "সঠিক কুপন কোড এবং ০ থেকে ১০০-এর মধ্যে পার্সেন্টেজ দিন।";
                return RedirectToAction(nameof(Dashboard), new { tab = "coupons" });
            }

            string normalizedCode = code.Trim().ToUpperInvariant();

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            using var cmd = conn.CreateCommand();
            cmd.BindByName = true;
            cmd.CommandText = @"
        INSERT INTO SAMIR.COUPONS (CODE, PERCENT, MIN_ORDER, IS_ACTIVE)
        VALUES (:p_code, :p_percent, :p_min_order, 1)";
            cmd.Parameters.Add(new OracleParameter("p_code", normalizedCode));
            cmd.Parameters.Add(new OracleParameter("p_percent", percent));
            cmd.Parameters.Add(new OracleParameter("p_min_order", minOrder < 0 ? 0 : minOrder));

            await cmd.ExecuteNonQueryAsync();
            TempData["SuccessMessage"] = $"কুপন '{normalizedCode}' সফলভাবে তৈরি হয়েছে।";
            return RedirectToAction(nameof(Dashboard));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleCoupon(long couponId)
        {
            var denied = DenyIfNotAdmin();
            if (denied != null) return denied;

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            using var cmd = conn.CreateCommand();
            cmd.BindByName = true;
            cmd.CommandText = @"
        UPDATE SAMIR.COUPONS
        SET IS_ACTIVE = CASE WHEN NVL(IS_ACTIVE, 0) = 1 THEN 0 ELSE 1 END
        WHERE ID = :p_id";
            cmd.Parameters.Add(new OracleParameter("p_id", couponId));
            await cmd.ExecuteNonQueryAsync();

            TempData["SuccessMessage"] = "কুপনের স্ট্যাটাস আপডেট করা হয়েছে।";
            return RedirectToAction(nameof(Dashboard));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateSupportTicket(string subject)
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            if (string.IsNullOrWhiteSpace(userIdStr))
                return RedirectToAction("Login", "Account");

            if (string.IsNullOrWhiteSpace(subject))
            {
                TempData["ErrorMessage"] = "সাপোর্ট টিকিটের বিষয় (Subject) লিখুন।";
                return RedirectToAction(nameof(Dashboard));
            }

            long userId = long.Parse(userIdStr);

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            using var cmd = conn.CreateCommand();
            cmd.BindByName = true;
            cmd.CommandText = @"
        INSERT INTO SAMIR.SUPPORT_TICKETS (USER_ID, SUBJECT, IS_OPEN)
        VALUES (:p_user_id, :p_subject, 1)";
            cmd.Parameters.Add(new OracleParameter("p_user_id", userId));
            cmd.Parameters.Add(new OracleParameter("p_subject", subject.Trim()));

            await cmd.ExecuteNonQueryAsync();
            TempData["SuccessMessage"] = "নতুন সাপোর্ট টিকিট যুক্ত হয়েছে।";
            return RedirectToAction(nameof(Dashboard));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleTicketStatus(long ticketId)
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode") ?? "";
            if (string.IsNullOrWhiteSpace(userIdStr) || (roleCode != "ADMIN" && roleCode != "STAFF"))
                return RedirectToAction("Login", "Account");

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            using var cmd = conn.CreateCommand();
            cmd.BindByName = true;
            cmd.CommandText = @"
        UPDATE SAMIR.SUPPORT_TICKETS
        SET IS_OPEN = CASE WHEN NVL(IS_OPEN, 0) = 1 THEN 0 ELSE 1 END
        WHERE ID = :p_id";
            cmd.Parameters.Add(new OracleParameter("p_id", ticketId));
            await cmd.ExecuteNonQueryAsync();

            TempData["SuccessMessage"] = "সাপোর্ট টিকিটের স্ট্যাটাস পরিবর্তন করা হয়েছে।";
            return RedirectToAction(nameof(Dashboard));
        }

        [HttpGet]
        public async Task<IActionResult> ExportReportCsv()
        {
            var denied = DenyIfNotAdmin();
            if (denied != null) return denied;

            var sb = new StringBuilder();
            sb.AppendLine("Section,Metric,Value");

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            using (var uCmd = conn.CreateCommand())
            {
                uCmd.CommandText = "SELECT COUNT(*) FROM SAMIR.USERS";
                sb.AppendLine($"Users,TotalUsers,{await uCmd.ExecuteScalarAsync()}");
            }

            if (await TableExistsAsync(conn, "SAMIR", "ORDERS"))
            {
                using var oCmd = conn.CreateCommand();
                oCmd.CommandText = "SELECT COUNT(*), NVL(SUM(TOTAL), 0) FROM SAMIR.ORDERS";
                using var r = await oCmd.ExecuteReaderAsync();
                if (await r.ReadAsync())
                {
                    sb.AppendLine($"Orders,TotalOrders,{r[0]}");
                    sb.AppendLine($"Orders,TotalRevenue,{r[1]}");
                }
            }

            byte[] bytes = Encoding.UTF8.GetBytes(sb.ToString());
            return File(bytes, "text/csv", $"aratdar_report_{DateTime.Now:yyyyMMdd_HHmm}.csv");
        }
        [HttpGet]
        public async Task<IActionResult> Orders(long? selectedOrderId = null)
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode") ?? "";

            if (string.IsNullOrWhiteSpace(userIdStr))
                return RedirectToAction("Login", "Account", new { role = "ADMIN" });

            if (roleCode != "ADMIN" && roleCode != "STAFF")
            {
                TempData["ErrorMessage"] = "অর্ডার ম্যানেজমেন্টে প্রবেশের অনুমতি নেই।";
                return RedirectToAction("Index", "Home");
            }

            var vm = await BuildOrdersPageViewModelAsync(new CreateOrderViewModel(), selectedOrderId);
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateOrder(CreateOrderViewModel model)
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode") ?? "";

            if (string.IsNullOrWhiteSpace(userIdStr) || (roleCode != "ADMIN" && roleCode != "STAFF"))
                return RedirectToAction("Login", "Account", new { role = "ADMIN" });

            if (model.UserId <= 0 || model.AreaId <= 0 || model.ProductId <= 0 || model.Qty <= 0)
            {
                TempData["ErrorMessage"] = "ক্রেতা, এলাকা, প্রোডাক্ট এবং সঠিক পরিমাণ নির্বাচন করুন।";
                var invalidVm = await BuildOrdersPageViewModelAsync(model, null);
                return View("Orders", invalidVm);
            }

            long changedByUserId = long.Parse(userIdStr);

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();

            try
            {
                // প্রোডাক্টের ইউনিট প্রাইস ডাটাবেস থেকে নিন
                decimal unitPrice = 0m;
                string priceCol = await ColumnExistsAsync(conn, "SAMIR", "PRODUCTS", "PRICE") ? "PRICE"
                                : await ColumnExistsAsync(conn, "SAMIR", "PRODUCTS", "UNIT_PRICE") ? "UNIT_PRICE"
                                : "";

                if (!string.IsNullOrEmpty(priceCol))
                {
                    using var pCmd = conn.CreateCommand();
                    pCmd.Transaction = tx;
                    pCmd.BindByName = true;
                    pCmd.CommandText = $"SELECT NVL({priceCol}, 0) FROM SAMIR.PRODUCTS WHERE ID = :p_pid";
                    pCmd.Parameters.Add(new OracleParameter("p_pid", model.ProductId));
                    var pObj = await pCmd.ExecuteScalarAsync();
                    unitPrice = (pObj == null || pObj == DBNull.Value) ? 0m : Convert.ToDecimal(pObj);
                }

                decimal subtotal = unitPrice * model.Qty;
                decimal delivery = model.DeliveryCharge < 0 ? 0m : model.DeliveryCharge;
                decimal discount = model.Discount < 0 ? 0m : model.Discount;
                int pointsUsed = model.PointsUsed < 0 ? 0 : model.PointsUsed;

                // কুপন সিলেক্ট করা থাকলে পার্সেন্টেজ ডিসকাউন্ট হিসাব করুন (যদি ম্যানুয়াল ডিসকাউন্ট ০ থাকে)
                if (model.CouponId.HasValue && model.CouponId.Value > 0 && discount == 0m)
                {
                    using var cCmd = conn.CreateCommand();
                    cCmd.Transaction = tx;
                    cCmd.BindByName = true;
                    cCmd.CommandText = "SELECT PERCENT, MIN_ORDER FROM SAMIR.COUPONS WHERE ID = :p_cid AND NVL(IS_ACTIVE, 0) = 1";
                    cCmd.Parameters.Add(new OracleParameter("p_cid", model.CouponId.Value));
                    using var cReader = await cCmd.ExecuteReaderAsync();
                    if (await cReader.ReadAsync())
                    {
                        decimal pct = Convert.ToDecimal(cReader["PERCENT"]);
                        decimal minOrd = Convert.ToDecimal(cReader["MIN_ORDER"]);
                        if (subtotal >= minOrd)
                        {
                            discount = Math.Round((subtotal * pct) / 100m, 2);
                        }
                    }
                }

                decimal total = subtotal + delivery - discount - pointsUsed;
                if (total < 0) total = 0m;

                string orderCode = $"ORD-{DateTime.Now:yyyyMMddHHmmss}-{Random.Shared.Next(100, 999)}";
                long newOrderId = 0;

                // ১. SAMIR.ORDERS-এ ইনসার্ট এবং নতুন ID রিটার্ন নিন
                using (var ordCmd = conn.CreateCommand())
                {
                    ordCmd.Transaction = tx;
                    ordCmd.BindByName = true;
                    ordCmd.CommandText = @"
                INSERT INTO SAMIR.ORDERS
                (
                    ORDER_CODE, USER_ID, AREA_ID, STATUS,
                    SUBTOTAL, DELIVERY_CHARGE, DISCOUNT, POINTS_USED,
                    TOTAL, COUPON_ID, DELIVERY_BY_USER_ID
                )
                VALUES
                (
                    :p_code, :p_uid, :p_aid, 'PENDING',
                    :p_sub, :p_del, :p_disc, :p_pts,
                    :p_tot, :p_cid, NULL
                )
                RETURNING ID INTO :p_new_id";

                    ordCmd.Parameters.Add(new OracleParameter("p_code", orderCode));
                    ordCmd.Parameters.Add(new OracleParameter("p_uid", model.UserId));
                    ordCmd.Parameters.Add(new OracleParameter("p_aid", model.AreaId));
                    ordCmd.Parameters.Add(new OracleParameter("p_sub", subtotal));
                    ordCmd.Parameters.Add(new OracleParameter("p_del", delivery));
                    ordCmd.Parameters.Add(new OracleParameter("p_disc", discount));
                    ordCmd.Parameters.Add(new OracleParameter("p_pts", pointsUsed));
                    ordCmd.Parameters.Add(new OracleParameter("p_tot", total));
                    ordCmd.Parameters.Add(new OracleParameter("p_cid", (model.CouponId.HasValue && model.CouponId.Value > 0) ? model.CouponId.Value : DBNull.Value));

                    var outIdParam = new OracleParameter("p_new_id", OracleDbType.Int64)
                    {
                        Direction = System.Data.ParameterDirection.Output
                    };
                    ordCmd.Parameters.Add(outIdParam);

                    await ordCmd.ExecuteNonQueryAsync();
                    newOrderId = Convert.ToInt64(outIdParam.Value.ToString());
                }

                // ২. SAMIR.ORDER_ITEMS-এ আইটেম ইনসার্ট
                using (var itemCmd = conn.CreateCommand())
                {
                    itemCmd.Transaction = tx;
                    itemCmd.BindByName = true;
                    itemCmd.CommandText = @"
                INSERT INTO SAMIR.ORDER_ITEMS (ORDER_ID, PRODUCT_ID, QTY, UNIT_PRICE)
                VALUES (:p_oid, :p_pid, :p_qty, :p_price)";
                    itemCmd.Parameters.Add(new OracleParameter("p_oid", newOrderId));
                    itemCmd.Parameters.Add(new OracleParameter("p_pid", model.ProductId));
                    itemCmd.Parameters.Add(new OracleParameter("p_qty", model.Qty));
                    itemCmd.Parameters.Add(new OracleParameter("p_price", unitPrice));
                    await itemCmd.ExecuteNonQueryAsync();
                }

                // ৩. SAMIR.ORDER_STATUS_HISTORY-এ প্রাথমিক স্ট্যাটাস 'PENDING' রেকর্ড করুন
                using (var histCmd = conn.CreateCommand())
                {
                    histCmd.Transaction = tx;
                    histCmd.BindByName = true;
                    histCmd.CommandText = @"
                INSERT INTO SAMIR.ORDER_STATUS_HISTORY (ORDER_ID, STATUS, CHANGED_BY)
                VALUES (:p_oid, 'PENDING', :p_by)";
                    histCmd.Parameters.Add(new OracleParameter("p_oid", newOrderId));
                    histCmd.Parameters.Add(new OracleParameter("p_by", changedByUserId));
                    await histCmd.ExecuteNonQueryAsync();
                }

                tx.Commit();
                TempData["SuccessMessage"] = $"নতুন অর্ডার ({orderCode}) সফলভাবে তৈরি হয়েছে।";
                return RedirectToAction(nameof(Orders), new { selectedOrderId = newOrderId });
            }
            catch (Exception ex)
            {
                tx.Rollback();
                TempData["ErrorMessage"] = $"অর্ডার তৈরি করতে সমস্যা হয়েছে: {ex.Message}";
                var errVm = await BuildOrdersPageViewModelAsync(model, null);
                return View("Orders", errVm);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateOrderStatus(long orderId, string status)
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode") ?? "";

            if (string.IsNullOrWhiteSpace(userIdStr) || (roleCode != "ADMIN" && roleCode != "STAFF"))
                return RedirectToAction("Login", "Account", new { role = "ADMIN" });

            var allowedStatuses = new HashSet<string> { "PENDING", "CONFIRMED", "PROCESSING", "SHIPPED", "DELIVERED", "CANCELLED" };
            string cleanStatus = (status ?? "PENDING").Trim().ToUpperInvariant();
            if (!allowedStatuses.Contains(cleanStatus))
            {
                TempData["ErrorMessage"] = "অবৈধ স্ট্যাটাস নির্বাচন করা হয়েছে।";
                return RedirectToAction(nameof(Orders), new { selectedOrderId = orderId });
            }

            long changedByUserId = long.Parse(userIdStr);

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();

            try
            {
                using (var updCmd = conn.CreateCommand())
                {
                    updCmd.Transaction = tx;
                    updCmd.BindByName = true;
                    updCmd.CommandText = "UPDATE SAMIR.ORDERS SET STATUS = :p_status WHERE ID = :p_oid";
                    updCmd.Parameters.Add(new OracleParameter("p_status", cleanStatus));
                    updCmd.Parameters.Add(new OracleParameter("p_oid", orderId));
                    await updCmd.ExecuteNonQueryAsync();
                }

                using (var histCmd = conn.CreateCommand())
                {
                    histCmd.Transaction = tx;
                    histCmd.BindByName = true;
                    histCmd.CommandText = @"
                INSERT INTO SAMIR.ORDER_STATUS_HISTORY (ORDER_ID, STATUS, CHANGED_BY)
                VALUES (:p_oid, :p_status, :p_by)";
                    histCmd.Parameters.Add(new OracleParameter("p_oid", orderId));
                    histCmd.Parameters.Add(new OracleParameter("p_status", cleanStatus));
                    histCmd.Parameters.Add(new OracleParameter("p_by", changedByUserId));
                    await histCmd.ExecuteNonQueryAsync();
                }

                tx.Commit();
                TempData["SuccessMessage"] = $"অর্ডার #{orderId} এর স্ট্যাটাস '{cleanStatus}' করা হয়েছে এবং হিস্টোরিতে সেভ হয়েছে।";
            }
            catch (Exception ex)
            {
                tx.Rollback();
                TempData["ErrorMessage"] = $"স্ট্যাটাস আপডেট ব্যর্থ: {ex.Message}";
            }

            return RedirectToAction(nameof(Orders), new { selectedOrderId = orderId });
        }

        private async Task<OrdersPageViewModel> BuildOrdersPageViewModelAsync(CreateOrderViewModel formModel, long? selectedOrderId)
        {
            var vm = new OrdersPageViewModel
            {
                NewOrder = formModel,
                SelectedOrderId = selectedOrderId
            };

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            // Users dropdown
            using (var uCmd = conn.CreateCommand())
            {
                uCmd.CommandText = "SELECT ID, NVL(NAME_EN, NAME_BN) AS NAME_LBL, PHONE FROM SAMIR.USERS ORDER BY ID DESC";
                using var r = await uCmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    vm.NewOrder.Users.Add(new SelectListItem
                    {
                        Value = r["ID"].ToString(),
                        Text = $"{r["NAME_LBL"]} ({r["PHONE"]})"
                    });
                }
            }

            // Areas dropdown
            using (var aCmd = conn.CreateCommand())
            {
                aCmd.CommandText = "SELECT ID, NVL(NAME_EN, NAME_BN) AS AREA_LBL FROM SAMIR.AREAS ORDER BY AREA_LBL ASC";
                using var r = await aCmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    vm.NewOrder.Areas.Add(new SelectListItem
                    {
                        Value = r["ID"].ToString(),
                        Text = r["AREA_LBL"]?.ToString() ?? ""
                    });
                }
            }

            // Products dropdown
            if (await TableExistsAsync(conn, "SAMIR", "PRODUCTS"))
            {
                bool hasPrice = await ColumnExistsAsync(conn, "SAMIR", "PRODUCTS", "PRICE");
                string sql = hasPrice
                    ? "SELECT ID, NVL(NAME_EN, NAME_BN) AS P_LBL, NVL(PRICE, 0) AS P_PRICE FROM SAMIR.PRODUCTS ORDER BY ID DESC"
                    : "SELECT ID, NVL(NAME_EN, NAME_BN) AS P_LBL, 0 AS P_PRICE FROM SAMIR.PRODUCTS ORDER BY ID DESC";

                using var pCmd = conn.CreateCommand();
                pCmd.CommandText = sql;
                using var r = await pCmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    vm.NewOrder.Products.Add(new SelectListItem
                    {
                        Value = r["ID"].ToString(),
                        Text = $"{r["P_LBL"]} (৳{Convert.ToDecimal(r["P_PRICE"]):N0})"
                    });
                }
            }

            // Active Coupons dropdown
            if (await TableExistsAsync(conn, "SAMIR", "COUPONS"))
            {
                using var cCmd = conn.CreateCommand();
                cCmd.CommandText = "SELECT ID, CODE, PERCENT FROM SAMIR.COUPONS WHERE NVL(IS_ACTIVE, 0) = 1 ORDER BY CODE ASC";
                using var r = await cCmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    vm.NewOrder.Coupons.Add(new SelectListItem
                    {
                        Value = r["ID"].ToString(),
                        Text = $"{r["CODE"]} (-{r["PERCENT"]}%)"
                    });
                }
            }

            // Orders list
            using (var oCmd = conn.CreateCommand())
            {
                oCmd.CommandText = @"
            SELECT O.ID, O.ORDER_CODE,
                   NVL(U.NAME_EN, U.NAME_BN) AS CUST_NAME, U.PHONE,
                   NVL(A.NAME_EN, A.NAME_BN) AS AREA_NAME,
                   O.STATUS, O.SUBTOTAL, NVL(O.DELIVERY_CHARGE, 0) AS DELIVERY_CHARGE,
                   NVL(O.DISCOUNT, 0) AS DISCOUNT, NVL(O.POINTS_USED, 0) AS POINTS_USED,
                   O.TOTAL, C.CODE AS COUPON_CODE
            FROM SAMIR.ORDERS O
            INNER JOIN SAMIR.USERS U ON O.USER_ID = U.ID
            INNER JOIN SAMIR.AREAS A ON O.AREA_ID = A.ID
            LEFT JOIN SAMIR.COUPONS C ON O.COUPON_ID = C.ID
            ORDER BY O.ID DESC";

                using var r = await oCmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    vm.Orders.Add(new OrderListRowViewModel
                    {
                        Id = Convert.ToInt64(r["ID"]),
                        OrderCode = r["ORDER_CODE"]?.ToString() ?? "",
                        CustomerName = r["CUST_NAME"]?.ToString() ?? "",
                        CustomerPhone = r["PHONE"]?.ToString() ?? "",
                        AreaName = r["AREA_NAME"]?.ToString() ?? "",
                        Status = r["STATUS"]?.ToString() ?? "PENDING",
                        Subtotal = Convert.ToDecimal(r["SUBTOTAL"]),
                        DeliveryCharge = Convert.ToDecimal(r["DELIVERY_CHARGE"]),
                        Discount = Convert.ToDecimal(r["DISCOUNT"]),
                        PointsUsed = Convert.ToInt32(r["POINTS_USED"]),
                        Total = Convert.ToDecimal(r["TOTAL"]),
                        CouponCode = r["COUPON_CODE"] == DBNull.Value ? null : r["COUPON_CODE"]?.ToString()
                    });
                }
            }

            // প্রতিটি অর্ডারের ORDER_ITEMS এবং ORDER_STATUS_HISTORY লোড করুন
            foreach (var ord in vm.Orders)
            {
                if (await TableExistsAsync(conn, "SAMIR", "ORDER_ITEMS"))
                {
                    using var oiCmd = conn.CreateCommand();
                    oiCmd.BindByName = true;
                    oiCmd.CommandText = @"
                SELECT OI.ID, OI.PRODUCT_ID, NVL(P.NAME_EN, P.NAME_BN) AS P_NAME,
                       OI.QTY, OI.UNIT_PRICE
                FROM SAMIR.ORDER_ITEMS OI
                LEFT JOIN SAMIR.PRODUCTS P ON OI.PRODUCT_ID = P.ID
                WHERE OI.ORDER_ID = :p_oid
                ORDER BY OI.ID ASC";
                    oiCmd.Parameters.Add(new OracleParameter("p_oid", ord.Id));
                    using var oiReader = await oiCmd.ExecuteReaderAsync();
                    while (await oiReader.ReadAsync())
                    {
                        ord.Items.Add(new OrderItemDetailRow
                        {
                            Id = Convert.ToInt64(oiReader["ID"]),
                            ProductId = Convert.ToInt64(oiReader["PRODUCT_ID"]),
                            ProductName = oiReader["P_NAME"] == DBNull.Value ? $"Product #{oiReader["PRODUCT_ID"]}" : oiReader["P_NAME"]?.ToString() ?? "",
                            Qty = Convert.ToInt32(oiReader["QTY"]),
                            UnitPrice = Convert.ToDecimal(oiReader["UNIT_PRICE"])
                        });
                    }
                }

                if (await TableExistsAsync(conn, "SAMIR", "ORDER_STATUS_HISTORY"))
                {
                    using var hCmd = conn.CreateCommand();
                    hCmd.BindByName = true;
                    hCmd.CommandText = @"
                SELECT H.ID, H.STATUS, NVL(U.NAME_EN, U.NAME_BN) AS BY_NAME,
                       TO_CHAR(H.CHANGED_AT, 'DD-MON-YYYY HH24:MI') AS CHANGED_AT_TXT
                FROM SAMIR.ORDER_STATUS_HISTORY H
                LEFT JOIN SAMIR.USERS U ON H.CHANGED_BY = U.ID
                WHERE H.ORDER_ID = :p_oid
                ORDER BY H.ID DESC";
                    hCmd.Parameters.Add(new OracleParameter("p_oid", ord.Id));
                    using var hReader = await hCmd.ExecuteReaderAsync();
                    while (await hReader.ReadAsync())
                    {
                        ord.History.Add(new OrderStatusHistoryRow
                        {
                            Id = Convert.ToInt64(hReader["ID"]),
                            Status = hReader["STATUS"]?.ToString() ?? "",
                            ChangedByName = hReader["BY_NAME"] == DBNull.Value ? "System" : hReader["BY_NAME"]?.ToString(),
                            ChangedAtText = hReader["CHANGED_AT_TXT"]?.ToString() ?? ""
                        });
                    }
                }
            }

            if (!vm.SelectedOrderId.HasValue && vm.Orders.Count > 0)
            {
                vm.SelectedOrderId = vm.Orders.First().Id;
            }

            return vm;
        }
        [HttpGet]
        public async Task<IActionResult> Products(long? selectedProductId = null)
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode") ?? "";

            if (string.IsNullOrWhiteSpace(userIdStr))
                return RedirectToAction("Login", "Account", new { role = "ADMIN" });

            if (roleCode != "ADMIN" && roleCode != "STAFF")
            {
                TempData["ErrorMessage"] = "প্রোডাক্ট ম্যানেজমেন্টে প্রবেশের অনুমতি নেই।";
                return RedirectToAction("Index", "Home");
            }

            var vm = await BuildProductsPageViewModelAsync(new CreateProductViewModel(), selectedProductId);
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateProduct(
     [Bind(Prefix = "NewProduct")] CreateProductViewModel model,
     [FromServices] IWebHostEnvironment env)
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode") ?? "";

            if (string.IsNullOrWhiteSpace(userIdStr) || (roleCode != "ADMIN" && roleCode != "STAFF"))
                return RedirectToAction("Login", "Account", new { role = "ADMIN" });

            model ??= new CreateProductViewModel();

            // যদি Prefix ছাড়া ফর্ম সাবমিট হয়, তবে Request.Form থেকে ব্যাকআপ মান নিন
            string nameBn = !string.IsNullOrWhiteSpace(model.NameBn)
                ? model.NameBn.Trim()
                : (Request.Form["NameBn"].ToString() ?? "").Trim();

            string nameEn = !string.IsNullOrWhiteSpace(model.NameEn)
                ? model.NameEn.Trim()
                : (Request.Form["NameEn"].ToString() ?? "").Trim();

            int categoryId = model.CategoryId;
            if (categoryId <= 0 && int.TryParse(Request.Form["CategoryId"], out int fallbackCatId))
            {
                categoryId = fallbackCatId;
            }

            int? unitId = model.UnitId.HasValue && model.UnitId.Value > 0 ? model.UnitId.Value : null;
            if (!unitId.HasValue)
            {
                if (int.TryParse(Request.Form["NewProduct.UnitId"], out int prefixedUnitId) && prefixedUnitId > 0)
                {
                    unitId = prefixedUnitId;
                }
                else if (int.TryParse(Request.Form["UnitId"], out int fallbackUnitId) && fallbackUnitId > 0)
                {
                    unitId = fallbackUnitId;
                }
            }

            if (string.IsNullOrWhiteSpace(nameBn) || string.IsNullOrWhiteSpace(nameEn) || categoryId <= 0)
            {
                TempData["ErrorMessage"] = "বাংলা নাম, ইংরেজি নাম এবং ক্যাটাগরি সঠিকভাবে নির্বাচন করুন।";
                model.NameBn = nameBn;
                model.NameEn = nameEn;
                model.CategoryId = categoryId;
                model.UnitId = unitId;
                var invalidVm = await BuildProductsPageViewModelAsync(model, null);
                return View("Products", invalidVm);
            }

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();

            try
            {
                long newProductId = 0;

                using (var prodCmd = conn.CreateCommand())
                {
                    prodCmd.Transaction = tx;
                    prodCmd.BindByName = true;
                    prodCmd.CommandText = @"
                INSERT INTO SAMIR.PRODUCTS
                (
                    NAME_BN, NAME_EN, CATEGORY_ID, UNIT_ID, PRICE, STOCK, IS_ACTIVE, CLICK_COUNT
                )
                VALUES
                (
                    :p_name_bn, :p_name_en, :p_cat_id, :p_unit_id, :p_price, :p_stock, :p_active, 0
                )
                RETURNING ID INTO :p_new_id";

                    prodCmd.Parameters.Add(new OracleParameter("p_name_bn", nameBn));
                    prodCmd.Parameters.Add(new OracleParameter("p_name_en", nameEn));
                    prodCmd.Parameters.Add(new OracleParameter("p_cat_id", categoryId));
                    prodCmd.Parameters.Add(new OracleParameter("p_unit_id", unitId.HasValue ? (object)unitId.Value : DBNull.Value));
                    prodCmd.Parameters.Add(new OracleParameter("p_price", model.Price < 0 ? 0m : model.Price));
                    prodCmd.Parameters.Add(new OracleParameter("p_stock", model.Stock < 0 ? 0 : model.Stock));
                    prodCmd.Parameters.Add(new OracleParameter("p_active", model.IsActive == 0 ? 0 : 1));

                    var outIdParam = new OracleParameter("p_new_id", OracleDbType.Int64)
                    {
                        Direction = System.Data.ParameterDirection.Output
                    };
                    prodCmd.Parameters.Add(outIdParam);

                    await prodCmd.ExecuteNonQueryAsync();
                    newProductId = Convert.ToInt64(outIdParam.Value.ToString());
                }

                string? resolvedImagePath = await ResolveProductImagePathAsync(model.ImageFile, model.ImagePathOrUrl, env);
                if (!string.IsNullOrWhiteSpace(resolvedImagePath) && await TableExistsAsync(conn, "SAMIR", "PRODUCT_IMAGES"))
                {
                    using var imgCmd = conn.CreateCommand();
                    imgCmd.Transaction = tx;
                    imgCmd.BindByName = true;
                    imgCmd.CommandText = @"
                INSERT INTO SAMIR.PRODUCT_IMAGES (PRODUCT_ID, IMAGE_PATH, IS_PRIMARY)
                VALUES (:p_pid, :p_path, 1)";
                    imgCmd.Parameters.Add(new OracleParameter("p_pid", newProductId));
                    imgCmd.Parameters.Add(new OracleParameter("p_path", resolvedImagePath));
                    await imgCmd.ExecuteNonQueryAsync();
                }

                tx.Commit();
                TempData["SuccessMessage"] = $"নতুন প্রোডাক্ট '{nameEn}' (#{newProductId}) সফলভাবে যুক্ত হয়েছে।";
                return RedirectToAction(nameof(Products), new { selectedProductId = newProductId });
            }
            catch (Exception ex)
            {
                tx.Rollback();
                TempData["ErrorMessage"] = $"প্রোডাক্ট যুক্ত করতে সমস্যা হয়েছে: {ex.Message}";
                model.UnitId = unitId;
                var errVm = await BuildProductsPageViewModelAsync(model, null);
                return View("Products", errVm);
            }
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateProduct(long productId, decimal price, int stock, int isActive)
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode") ?? "";

            if (string.IsNullOrWhiteSpace(userIdStr) || (roleCode != "ADMIN" && roleCode != "STAFF"))
                return RedirectToAction("Login", "Account", new { role = "ADMIN" });

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            using var cmd = conn.CreateCommand();
            cmd.BindByName = true;
            cmd.CommandText = @"
        UPDATE SAMIR.PRODUCTS
        SET PRICE = :p_price,
            STOCK = :p_stock,
            IS_ACTIVE = :p_active
        WHERE ID = :p_id";
            cmd.Parameters.Add(new OracleParameter("p_price", price < 0 ? 0m : price));
            cmd.Parameters.Add(new OracleParameter("p_stock", stock < 0 ? 0 : stock));
            cmd.Parameters.Add(new OracleParameter("p_active", isActive == 1 ? 1 : 0));
            cmd.Parameters.Add(new OracleParameter("p_id", productId));

            await cmd.ExecuteNonQueryAsync();
            TempData["SuccessMessage"] = $"প্রোডাক্ট #{productId} আপডেট করা হয়েছে।";
            return RedirectToAction(nameof(Products), new { selectedProductId = productId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddProductImage(long productId, IFormFile? imageFile, string? imagePathOrUrl, int isPrimary, [FromServices] IWebHostEnvironment env)
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode") ?? "";

            if (string.IsNullOrWhiteSpace(userIdStr) || (roleCode != "ADMIN" && roleCode != "STAFF"))
                return RedirectToAction("Login", "Account", new { role = "ADMIN" });

            string? resolvedPath = await ResolveProductImagePathAsync(imageFile, imagePathOrUrl, env);
            if (string.IsNullOrWhiteSpace(resolvedPath))
            {
                TempData["ErrorMessage"] = "ছবির ফাইল অথবা সঠিক Image Path/URL দিন।";
                return RedirectToAction(nameof(Products), new { selectedProductId = productId });
            }

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();

            try
            {
                int primaryFlag = isPrimary == 1 ? 1 : 0;
                if (primaryFlag == 1)
                {
                    using var resetCmd = conn.CreateCommand();
                    resetCmd.Transaction = tx;
                    resetCmd.BindByName = true;
                    resetCmd.CommandText = "UPDATE SAMIR.PRODUCT_IMAGES SET IS_PRIMARY = 0 WHERE PRODUCT_ID = :p_pid";
                    resetCmd.Parameters.Add(new OracleParameter("p_pid", productId));
                    await resetCmd.ExecuteNonQueryAsync();
                }

                using var insCmd = conn.CreateCommand();
                insCmd.Transaction = tx;
                insCmd.BindByName = true;
                insCmd.CommandText = @"
            INSERT INTO SAMIR.PRODUCT_IMAGES (PRODUCT_ID, IMAGE_PATH, IS_PRIMARY)
            VALUES (:p_pid, :p_path, :p_prim)";
                insCmd.Parameters.Add(new OracleParameter("p_pid", productId));
                insCmd.Parameters.Add(new OracleParameter("p_path", resolvedPath));
                insCmd.Parameters.Add(new OracleParameter("p_prim", primaryFlag));
                await insCmd.ExecuteNonQueryAsync();

                tx.Commit();
                TempData["SuccessMessage"] = "প্রোডাক্টের নতুন ছবি যুক্ত হয়েছে।";
            }
            catch (Exception ex)
            {
                tx.Rollback();
                TempData["ErrorMessage"] = $"ছবি যুক্ত করতে সমস্যা হয়েছে: {ex.Message}";
            }

            return RedirectToAction(nameof(Products), new { selectedProductId = productId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetPrimaryProductImage(long productId, long imageId)
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode") ?? "";

            if (string.IsNullOrWhiteSpace(userIdStr) || (roleCode != "ADMIN" && roleCode != "STAFF"))
                return RedirectToAction("Login", "Account", new { role = "ADMIN" });

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();

            try
            {
                using (var clrCmd = conn.CreateCommand())
                {
                    clrCmd.Transaction = tx;
                    clrCmd.BindByName = true;
                    clrCmd.CommandText = "UPDATE SAMIR.PRODUCT_IMAGES SET IS_PRIMARY = 0 WHERE PRODUCT_ID = :p_pid";
                    clrCmd.Parameters.Add(new OracleParameter("p_pid", productId));
                    await clrCmd.ExecuteNonQueryAsync();
                }

                using (var setCmd = conn.CreateCommand())
                {
                    setCmd.Transaction = tx;
                    setCmd.BindByName = true;
                    setCmd.CommandText = "UPDATE SAMIR.PRODUCT_IMAGES SET IS_PRIMARY = 1 WHERE ID = :p_img_id AND PRODUCT_ID = :p_pid";
                    setCmd.Parameters.Add(new OracleParameter("p_img_id", imageId));
                    setCmd.Parameters.Add(new OracleParameter("p_pid", productId));
                    await setCmd.ExecuteNonQueryAsync();
                }

                tx.Commit();
                TempData["SuccessMessage"] = "Primary Image আপডেট করা হয়েছে।";
            }
            catch (Exception ex)
            {
                tx.Rollback();
                TempData["ErrorMessage"] = $"Primary Image সেট করতে সমস্যা হয়েছে: {ex.Message}";
            }

            return RedirectToAction(nameof(Products), new { selectedProductId = productId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteProduct(long productId)
        {
            var denied = DenyIfNotAdmin();
            if (denied != null) return denied;

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            using var cmd = conn.CreateCommand();
            cmd.BindByName = true;
            cmd.CommandText = "DELETE FROM SAMIR.PRODUCTS WHERE ID = :p_id";
            cmd.Parameters.Add(new OracleParameter("p_id", productId));
            await cmd.ExecuteNonQueryAsync();

            TempData["SuccessMessage"] = $"প্রোডাক্ট #{productId} ডিলিট করা হয়েছে।";
            return RedirectToAction(nameof(Products));
        }

        private static async Task<string?> ResolveProductImagePathAsync(IFormFile? imageFile, string? imagePathOrUrl, IWebHostEnvironment env)
        {
            if (imageFile != null && imageFile.Length > 0)
            {
                string ext = Path.GetExtension(imageFile.FileName).ToLowerInvariant();
                var allowed = new HashSet<string> { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
                if (!allowed.Contains(ext))
                    return null;

                string folder = Path.Combine(env.WebRootPath ?? "wwwroot", "uploads", "products");
                Directory.CreateDirectory(folder);

                string fileName = $"{Guid.NewGuid():N}{ext}";
                string fullPath = Path.Combine(folder, fileName);

                using var stream = new FileStream(fullPath, FileMode.Create);
                await imageFile.CopyToAsync(stream);

                return $"/uploads/products/{fileName}";
            }

            if (!string.IsNullOrWhiteSpace(imagePathOrUrl))
            {
                string cleaned = imagePathOrUrl.Trim();
                if (!cleaned.StartsWith("/") && !cleaned.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !cleaned.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    cleaned = "/" + cleaned.TrimStart('~', '/');
                }
                return cleaned;
            }

            return null;
        }
        private async Task<ProductsPageViewModel> BuildProductsPageViewModelAsync(CreateProductViewModel formModel, long? selectedProductId)
        {
            var vm = new ProductsPageViewModel
            {
                NewProduct = formModel ?? new CreateProductViewModel(),
                SelectedProductId = selectedProductId
            };

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            // ১. Categories ড্রপডাউন লোড করুন
            using (var catCmd = conn.CreateCommand())
            {
                catCmd.CommandText = @"
            SELECT ID, NVL(NAME_BN, NAME_EN) AS CAT_LBL
            FROM SAMIR.CATEGORIES
            ORDER BY ID ASC";

                using var r = await catCmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    vm.NewProduct.Categories.Add(new SelectListItem
                    {
                        Value = Convert.ToInt32(r["ID"]).ToString(),
                        Text = r["CAT_LBL"]?.ToString() ?? ""
                    });
                }
            }

            // ১.৫ Units তালিকা (SAMIR.UNITS) লোড করুন
            using (var unitCmd = conn.CreateCommand())
            {
                unitCmd.CommandText = @"
            SELECT ID,
                   NVL(NAME_BN, NAME_EN) AS NAME_BN,
                   NVL(NAME_EN, NAME_BN) AS NAME_EN
            FROM SAMIR.UNITS
            WHERE NVL(IS_ACTIVE, 1) = 1
            ORDER BY ID ASC";

                using var r = await unitCmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    vm.Units.Add(new UnitItemViewModel
                    {
                        Id = Convert.ToInt32(r["ID"]),
                        NameBn = r["NAME_BN"]?.ToString() ?? "",
                        NameEn = r["NAME_EN"]?.ToString() ?? ""
                    });
                }
            }

            // ২. Products তালিকা (Unit সহ) লোড করুন
            using (var pCmd = conn.CreateCommand())
            {
                pCmd.CommandText = @"
            SELECT P.ID,
                   P.NAME_BN,
                   P.NAME_EN,
                   P.CATEGORY_ID,
                   NVL(C.NAME_BN, C.NAME_EN) AS CAT_NAME,
                   P.UNIT_ID,
                   NVL(U.NAME_BN, U.NAME_EN) AS UNIT_BN,
                   NVL(U.NAME_EN, U.NAME_BN) AS UNIT_EN,
                   NVL(P.PRICE, 0) AS PRICE,
                   NVL(P.STOCK, 0) AS STOCK,
                   NVL(P.IS_ACTIVE, 1) AS IS_ACTIVE,
                   NVL(P.CLICK_COUNT, 0) AS CLICK_COUNT
            FROM SAMIR.PRODUCTS P
            LEFT JOIN SAMIR.CATEGORIES C ON P.CATEGORY_ID = C.ID
            LEFT JOIN SAMIR.UNITS U ON P.UNIT_ID = U.ID
            ORDER BY P.ID DESC";

                using var r = await pCmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    vm.Products.Add(new ProductListRowViewModel
                    {
                        Id = Convert.ToInt64(r["ID"]),
                        NameBn = r["NAME_BN"]?.ToString() ?? "",
                        NameEn = r["NAME_EN"]?.ToString() ?? "",
                        CategoryId = Convert.ToInt32(r["CATEGORY_ID"]),
                        CategoryName = r["CAT_NAME"] == DBNull.Value ? "—" : (r["CAT_NAME"]?.ToString() ?? "—"),
                        UnitId = r["UNIT_ID"] == DBNull.Value ? null : Convert.ToInt32(r["UNIT_ID"]),
                        UnitNameBn = r["UNIT_BN"] == DBNull.Value ? "কেজি" : (r["UNIT_BN"]?.ToString() ?? "কেজি"),
                        UnitNameEn = r["UNIT_EN"] == DBNull.Value ? "kg" : (r["UNIT_EN"]?.ToString() ?? "kg"),
                        Price = Convert.ToDecimal(r["PRICE"]),
                        Stock = Convert.ToInt32(r["STOCK"]),
                        IsActive = Convert.ToInt32(r["IS_ACTIVE"]),
                        ClickCount = Convert.ToInt64(r["CLICK_COUNT"])
                    });
                }
            }

            // ৩. প্রতিটি প্রোডাক্টের ছবি (SAMIR.PRODUCT_IMAGES) লোড করুন
            foreach (var prod in vm.Products)
            {
                using var imgCmd = conn.CreateCommand();
                imgCmd.BindByName = true;
                imgCmd.CommandText = @"
            SELECT ID, PRODUCT_ID, IMAGE_PATH, NVL(IS_PRIMARY, 0) AS IS_PRIMARY
            FROM SAMIR.PRODUCT_IMAGES
            WHERE PRODUCT_ID = :p_pid
            ORDER BY IS_PRIMARY DESC, ID DESC";
                imgCmd.Parameters.Add(new OracleParameter("p_pid", prod.Id));

                using var imgReader = await imgCmd.ExecuteReaderAsync();
                while (await imgReader.ReadAsync())
                {
                    var imgRow = new ProductImageRowViewModel
                    {
                        Id = Convert.ToInt64(imgReader["ID"]),
                        ProductId = Convert.ToInt64(imgReader["PRODUCT_ID"]),
                        ImagePath = imgReader["IMAGE_PATH"]?.ToString() ?? "",
                        IsPrimary = Convert.ToInt32(imgReader["IS_PRIMARY"])
                    };
                    prod.Images.Add(imgRow);
                    if (imgRow.IsPrimary == 1 && string.IsNullOrWhiteSpace(prod.PrimaryImagePath))
                    {
                        prod.PrimaryImagePath = imgRow.ImagePath;
                    }
                }

                if (string.IsNullOrWhiteSpace(prod.PrimaryImagePath) && prod.Images.Count > 0)
                {
                    prod.PrimaryImagePath = prod.Images.First().ImagePath;
                }
            }

            if (!vm.SelectedProductId.HasValue && vm.Products.Count > 0)
            {
                vm.SelectedProductId = vm.Products.First().Id;
            }

            return vm;
        }
        private async Task<bool> UserHasCategoryPermissionAsync(OracleConnection conn, long userId, string roleCode)
        {
            if (string.Equals(roleCode, "ADMIN", StringComparison.OrdinalIgnoreCase))
                return true;

            var categoryCodes = new[] { "MANAGE_CATEGORIES", "CATEGORY_CREATE", "CREATE_CATEGORY", "CATEGORIES_MANAGE" };

            if (await TableExistsAsync(conn, "SAMIR", "USER_PERMISSIONS"))
            {
                bool hasUserId = await ColumnExistsAsync(conn, "SAMIR", "USER_PERMISSIONS", "USER_ID");
                bool hasPermId = await ColumnExistsAsync(conn, "SAMIR", "USER_PERMISSIONS", "PERMISSION_ID");
                if (hasUserId && hasPermId && await TableExistsAsync(conn, "SAMIR", "PERMISSIONS"))
                {
                    using var cmd = conn.CreateCommand();
                    cmd.BindByName = true;
                    cmd.CommandText = @"
                SELECT COUNT(1)
                FROM SAMIR.USER_PERMISSIONS UP
                INNER JOIN SAMIR.PERMISSIONS P ON UP.PERMISSION_ID = P.ID
                WHERE UP.USER_ID = :p_uid
                  AND UPPER(P.CODE) IN ('MANAGE_CATEGORIES', 'CATEGORY_CREATE', 'CREATE_CATEGORY', 'CATEGORIES_MANAGE')";
                    cmd.Parameters.Add(new OracleParameter("p_uid", userId));
                    var cnt = Convert.ToInt32(await cmd.ExecuteScalarAsync() ?? 0);
                    if (cnt > 0) return true;
                }
            }

            if (await TableExistsAsync(conn, "SAMIR", "ROLE_PERMISSIONS") && await TableExistsAsync(conn, "SAMIR", "PERMISSIONS"))
            {
                bool hasRoleCode = await ColumnExistsAsync(conn, "SAMIR", "ROLE_PERMISSIONS", "ROLE_CODE");
                bool hasPermId = await ColumnExistsAsync(conn, "SAMIR", "ROLE_PERMISSIONS", "PERMISSION_ID");
                if (hasRoleCode && hasPermId)
                {
                    using var cmd = conn.CreateCommand();
                    cmd.BindByName = true;
                    cmd.CommandText = @"
                SELECT COUNT(1)
                FROM SAMIR.ROLE_PERMISSIONS RP
                INNER JOIN SAMIR.PERMISSIONS P ON RP.PERMISSION_ID = P.ID
                WHERE UPPER(RP.ROLE_CODE) = UPPER(:p_role)
                  AND UPPER(P.CODE) IN ('MANAGE_CATEGORIES', 'CATEGORY_CREATE', 'CREATE_CATEGORY', 'CATEGORIES_MANAGE')";
                    cmd.Parameters.Add(new OracleParameter("p_role", roleCode));
                    var cnt = Convert.ToInt32(await cmd.ExecuteScalarAsync() ?? 0);
                    if (cnt > 0) return true;
                }
            }

            return false;
        }

        [HttpGet]
        public async Task<IActionResult> Categories()
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode") ?? "";

            if (string.IsNullOrWhiteSpace(userIdStr))
                return RedirectToAction("Login", "Account", new { role = "ADMIN" });

            if (roleCode != "ADMIN" && roleCode != "STAFF")
            {
                TempData["ErrorMessage"] = "ক্যাটাগরি পেজে প্রবেশের অনুমতি নেই।";
                return RedirectToAction("Index", "Home");
            }

            long userId = long.Parse(userIdStr);
            var vm = await BuildCategoriesPageViewModelAsync(userId, roleCode);
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateCategory(string nameBn, string nameEn)
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode") ?? "";

            if (string.IsNullOrWhiteSpace(userIdStr))
                return RedirectToAction("Login", "Account", new { role = "ADMIN" });

            long userId = long.Parse(userIdStr);

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            bool allowed = await UserHasCategoryPermissionAsync(conn, userId, roleCode);
            if (!allowed)
            {
                TempData["ErrorMessage"] = "শুধুমাত্র Admin অথবা যাদের ক্যাটাগরি তৈরির Permission দেওয়া আছে, তারাই ক্যাটাগরি তৈরি করতে পারবেন।";
                return RedirectToAction(nameof(Categories));
            }

            if (string.IsNullOrWhiteSpace(nameBn) || string.IsNullOrWhiteSpace(nameEn))
            {
                TempData["ErrorMessage"] = "বাংলা এবং ইংরেজি উভয় নাম আবশ্যক।";
                return RedirectToAction(nameof(Categories));
            }

            using var cmd = conn.CreateCommand();
            cmd.BindByName = true;
            cmd.CommandText = @"
        INSERT INTO SAMIR.CATEGORIES (NAME_BN, NAME_EN)
        VALUES (:p_bn, :p_en)";
            cmd.Parameters.Add(new OracleParameter("p_bn", nameBn.Trim()));
            cmd.Parameters.Add(new OracleParameter("p_en", nameEn.Trim()));
            await cmd.ExecuteNonQueryAsync();

            TempData["SuccessMessage"] = $"নতুন ক্যাটাগরি '{nameEn.Trim()}' ({nameBn.Trim()}) যুক্ত হয়েছে।";
            return RedirectToAction(nameof(Categories));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteCategory(int categoryId)
        {
            var userIdStr = HttpContext.Session.GetString("UserId");
            var roleCode = HttpContext.Session.GetString("RoleCode") ?? "";

            if (string.IsNullOrWhiteSpace(userIdStr))
                return RedirectToAction("Login", "Account", new { role = "ADMIN" });

            long userId = long.Parse(userIdStr);

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            if (!await UserHasCategoryPermissionAsync(conn, userId, roleCode))
            {
                TempData["ErrorMessage"] = "ক্যাটাগরি ডিলিট করার অনুমতি নেই।";
                return RedirectToAction(nameof(Categories));
            }

            try
            {
                using var cmd = conn.CreateCommand();
                cmd.BindByName = true;
                cmd.CommandText = "DELETE FROM SAMIR.CATEGORIES WHERE ID = :p_id";
                cmd.Parameters.Add(new OracleParameter("p_id", categoryId));
                await cmd.ExecuteNonQueryAsync();
                TempData["SuccessMessage"] = $"ক্যাটাগরি #{categoryId} ডিলিট করা হয়েছে।";
            }
            catch (OracleException ex) when (ex.Number == 2292)
            {
                TempData["ErrorMessage"] = "এই ক্যাটাগরির অধীনে প্রোডাক্ট থাকায় ডিলিট করা যাচ্ছে না।";
            }

            return RedirectToAction(nameof(Categories));
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateCategory(long id, string nameBn, string nameEn)
        {
            bool isEn = (HttpContext.Session.GetString("Lang") ?? "BN").ToUpperInvariant() == "EN";

            if (id <= 0 || string.IsNullOrWhiteSpace(nameEn))
            {
                TempData["ErrorMessage"] = isEn
                    ? "Invalid category data."
                    : "ক্যাটাগরির তথ্য সঠিক নয়।";
                return RedirectToAction(nameof(Categories));
            }

            try
            {
                using var conn = new OracleConnection(_connectionString);
                await conn.OpenAsync();

                using var cmd = conn.CreateCommand();
                cmd.BindByName = true;
                cmd.CommandText = @"
            UPDATE SAMIR.CATEGORIES
            SET NAME_BN = :p_name_bn,
                NAME_EN = :p_name_en
            WHERE ID = :p_id";

                cmd.Parameters.Add(new OracleParameter("p_name_bn", string.IsNullOrWhiteSpace(nameBn) ? nameEn.Trim() : nameBn.Trim()));
                cmd.Parameters.Add(new OracleParameter("p_name_en", nameEn.Trim()));
                cmd.Parameters.Add(new OracleParameter("p_id", id));

                int rowsAffected = await cmd.ExecuteNonQueryAsync();

                TempData["SuccessMessage"] = rowsAffected > 0
                    ? (isEn ? "Category updated successfully." : "ক্যাটাগরি সফলভাবে আপডেট হয়েছে।")
                    : (isEn ? "Category not found." : "ক্যাটাগরি খুঁজে পাওয়া যায়নি।");
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = isEn
                    ? "Failed to update category."
                    : "ক্যাটাগরি আপডেট করতে সমস্যা হয়েছে।";
            }

            return RedirectToAction(nameof(Categories));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreatePermission(string code)
        {
            var denied = DenyIfNotAdmin();
            if (denied != null) return denied;

            string cleanCode = (code ?? "").Trim().ToUpperInvariant().Replace(" ", "_");
            if (string.IsNullOrWhiteSpace(cleanCode))
            {
                TempData["ErrorMessage"] = "সঠিক Permission Code দিন (যেমন: MANAGE_CATEGORIES)।";
                return RedirectToAction(nameof(Categories));
            }

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            try
            {
                using var cmd = conn.CreateCommand();
                cmd.BindByName = true;
                cmd.CommandText = "INSERT INTO SAMIR.PERMISSIONS (CODE) VALUES (:p_code)";
                cmd.Parameters.Add(new OracleParameter("p_code", cleanCode));
                await cmd.ExecuteNonQueryAsync();
                TempData["SuccessMessage"] = $"নতুন Permission '{cleanCode}' যুক্ত হয়েছে।";
            }
            catch (OracleException ex) when (ex.Number == 1)
            {
                TempData["ErrorMessage"] = $"'{cleanCode}' Permission আগেই বিদ্যমান।";
            }

            return RedirectToAction(nameof(Categories));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignPermissionToUser(long targetUserId, int permissionId)
        {
            var denied = DenyIfNotAdmin();
            if (denied != null) return denied;

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            if (!await TableExistsAsync(conn, "SAMIR", "USER_PERMISSIONS"))
            {
                TempData["ErrorMessage"] = "SAMIR.USER_PERMISSIONS টেবিল পাওয়া যায়নি। ইউজারকে পারমিশন সেভ করতে হলে SAMIR.USER_PERMISSIONS (USER_ID, PERMISSION_ID) টেবিল তৈরি করুন।";
                return RedirectToAction(nameof(Categories));
            }

            using var chkCmd = conn.CreateCommand();
            chkCmd.BindByName = true;
            chkCmd.CommandText = "SELECT COUNT(1) FROM SAMIR.USER_PERMISSIONS WHERE USER_ID = :p_uid AND PERMISSION_ID = :p_pid";
            chkCmd.Parameters.Add(new OracleParameter("p_uid", targetUserId));
            chkCmd.Parameters.Add(new OracleParameter("p_pid", permissionId));
            int exists = Convert.ToInt32(await chkCmd.ExecuteScalarAsync() ?? 0);

            if (exists == 0)
            {
                using var insCmd = conn.CreateCommand();
                insCmd.BindByName = true;
                insCmd.CommandText = "INSERT INTO SAMIR.USER_PERMISSIONS (USER_ID, PERMISSION_ID) VALUES (:p_uid, :p_pid)";
                insCmd.Parameters.Add(new OracleParameter("p_uid", targetUserId));
                insCmd.Parameters.Add(new OracleParameter("p_pid", permissionId));
                await insCmd.ExecuteNonQueryAsync();
            }

            TempData["SuccessMessage"] = "ইউজারকে সফলভাবে Permission দেওয়া হয়েছে।";
            return RedirectToAction(nameof(Categories));
        }

        private async Task<CategoriesPageViewModel> BuildCategoriesPageViewModelAsync(long currentUserId, string roleCode)
        {
            bool isSuperAdmin = string.Equals(roleCode, "ADMIN", StringComparison.OrdinalIgnoreCase);
            string userName = HttpContext.Session.GetString("UserName") ?? roleCode;

            var vm = new CategoriesPageViewModel
            {
                IsSuperAdmin = isSuperAdmin,
                CurrentUserRole = roleCode,
                CurrentUserName = userName
            };

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            vm.CanCreateCategory = await UserHasCategoryPermissionAsync(conn, currentUserId, roleCode);

            // Categories + Product Count
            if (await TableExistsAsync(conn, "SAMIR", "CATEGORIES"))
            {
                bool hasProducts = await TableExistsAsync(conn, "SAMIR", "PRODUCTS");
                string sql = hasProducts
                    ? @"SELECT C.ID, C.NAME_BN, C.NAME_EN,
                       (SELECT COUNT(1) FROM SAMIR.PRODUCTS P WHERE P.CATEGORY_ID = C.ID) AS PROD_CNT
                FROM SAMIR.CATEGORIES C
                ORDER BY C.ID DESC"
                    : @"SELECT C.ID, C.NAME_BN, C.NAME_EN, 0 AS PROD_CNT
                FROM SAMIR.CATEGORIES C
                ORDER BY C.ID DESC";

                using var cCmd = conn.CreateCommand();
                cCmd.CommandText = sql;
                using var r = await cCmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    vm.Categories.Add(new CategoryRowViewModel
                    {
                        Id = Convert.ToInt32(r["ID"]),
                        NameBn = r["NAME_BN"]?.ToString() ?? "",
                        NameEn = r["NAME_EN"]?.ToString() ?? "",
                        ProductCount = Convert.ToInt32(r["PROD_CNT"])
                    });
                }
            }

            // Permissions list
            HashSet<int> assignedIds = new();
            if (await TableExistsAsync(conn, "SAMIR", "USER_PERMISSIONS"))
            {
                using var upCmd = conn.CreateCommand();
                upCmd.BindByName = true;
                upCmd.CommandText = "SELECT PERMISSION_ID FROM SAMIR.USER_PERMISSIONS WHERE USER_ID = :p_uid";
                upCmd.Parameters.Add(new OracleParameter("p_uid", currentUserId));
                using var upr = await upCmd.ExecuteReaderAsync();
                while (await upr.ReadAsync())
                {
                    assignedIds.Add(Convert.ToInt32(upr["PERMISSION_ID"]));
                }
            }

            if (await TableExistsAsync(conn, "SAMIR", "PERMISSIONS"))
            {
                using var pCmd = conn.CreateCommand();
                pCmd.CommandText = "SELECT ID, CODE FROM SAMIR.PERMISSIONS ORDER BY ID ASC";
                using var r = await pCmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    int pid = Convert.ToInt32(r["ID"]);
                    vm.Permissions.Add(new PermissionRowViewModel
                    {
                        Id = pid,
                        Code = r["CODE"]?.ToString() ?? "",
                        IsAssignedToCurrentUser = isSuperAdmin || assignedIds.Contains(pid)
                    });
                }
            }

            // Users list (for Admin permission assignment)
            if (isSuperAdmin && await TableExistsAsync(conn, "SAMIR", "USERS"))
            {
                using var uCmd = conn.CreateCommand();
                uCmd.CommandText = "SELECT ID, NVL(NAME_BN, NAME_EN) AS UNAME, PHONE FROM SAMIR.USERS ORDER BY ID DESC";
                using var r = await uCmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    long uid = Convert.ToInt64(r["ID"]);
                    string lbl = $"{r["UNAME"]} ({r["PHONE"]})";
                    vm.Users.Add((uid, lbl));
                }
            }

            return vm;
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateUnit(string nameBn, string nameEn)
        {
            bool isEn = (HttpContext.Session.GetString("Lang") ?? "BN").ToUpperInvariant() == "EN";

            if (string.IsNullOrWhiteSpace(nameEn) && string.IsNullOrWhiteSpace(nameBn))
            {
                TempData["ErrorMessage"] = isEn ? "Please enter a unit name." : "ইউনিটের নাম দিন।";
                return RedirectToAction(nameof(Products));
            }

            string finalEn = string.IsNullOrWhiteSpace(nameEn) ? nameBn.Trim() : nameEn.Trim();
            string finalBn = string.IsNullOrWhiteSpace(nameBn) ? finalEn : nameBn.Trim();

            try
            {
                using var conn = new OracleConnection(_connectionString);
                await conn.OpenAsync();

                using var cmd = conn.CreateCommand();
                cmd.BindByName = true;
                cmd.CommandText = @"
            INSERT INTO SAMIR.UNITS (NAME_BN, NAME_EN, IS_ACTIVE)
            VALUES (:p_bn, :p_en, 1)";

                cmd.Parameters.Add(new OracleParameter("p_bn", finalBn));
                cmd.Parameters.Add(new OracleParameter("p_en", finalEn));

                await cmd.ExecuteNonQueryAsync();
                TempData["SuccessMessage"] = isEn ? "Unit added successfully." : "নতুন ইউনিট যুক্ত হয়েছে।";
            }
            catch (Exception)
            {
                TempData["ErrorMessage"] = isEn ? "Failed to add unit." : "ইউনিট যুক্ত করতে সমস্যা হয়েছে।";
            }

            return RedirectToAction(nameof(Products));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateUnit(int id, string nameBn, string nameEn)
        {
            bool isEn = (HttpContext.Session.GetString("Lang") ?? "BN").ToUpperInvariant() == "EN";

            if (id <= 0 || (string.IsNullOrWhiteSpace(nameEn) && string.IsNullOrWhiteSpace(nameBn)))
            {
                TempData["ErrorMessage"] = isEn ? "Invalid unit details." : "ইউনিটের তথ্য সঠিক নয়।";
                return RedirectToAction(nameof(Products));
            }

            string finalEn = string.IsNullOrWhiteSpace(nameEn) ? nameBn.Trim() : nameEn.Trim();
            string finalBn = string.IsNullOrWhiteSpace(nameBn) ? finalEn : nameBn.Trim();

            try
            {
                using var conn = new OracleConnection(_connectionString);
                await conn.OpenAsync();

                using var cmd = conn.CreateCommand();
                cmd.BindByName = true;
                cmd.CommandText = @"
            UPDATE SAMIR.UNITS
            SET NAME_BN = :p_bn,
                NAME_EN = :p_en
            WHERE ID = :p_id";

                cmd.Parameters.Add(new OracleParameter("p_bn", finalBn));
                cmd.Parameters.Add(new OracleParameter("p_en", finalEn));
                cmd.Parameters.Add(new OracleParameter("p_id", id));

                int rows = await cmd.ExecuteNonQueryAsync();
                TempData["SuccessMessage"] = rows > 0
                    ? (isEn ? "Unit updated successfully." : "ইউনিট সফলভাবে আপডেট হয়েছে।")
                    : (isEn ? "Unit not found." : "ইউনিট খুঁজে পাওয়া যায়নি।");
            }
            catch (Exception)
            {
                TempData["ErrorMessage"] = isEn ? "Failed to update unit." : "ইউনিট আপডেট করতে সমস্যা হয়েছে।";
            }

            return RedirectToAction(nameof(Products));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteUnit(int id)
        {
            bool isEn = (HttpContext.Session.GetString("Lang") ?? "BN").ToUpperInvariant() == "EN";

            if (id <= 0)
            {
                TempData["ErrorMessage"] = isEn ? "Invalid unit ID." : "সঠিক ইউনিট আইডি পাওয়া যায়নি।";
                return RedirectToAction(nameof(Products));
            }

            try
            {
                using var conn = new OracleConnection(_connectionString);
                await conn.OpenAsync();

                // কোনো প্রোডাক্টে এই ইউনিট ব্যবহার করা হচ্ছে কি না যাচাই
                using var checkCmd = conn.CreateCommand();
                checkCmd.BindByName = true;
                checkCmd.CommandText = @"
            SELECT COUNT(*)
            FROM SAMIR.PRODUCTS
            WHERE UNIT_ID = :p_id";
                checkCmd.Parameters.Add(new OracleParameter("p_id", id));

                int inUseCount = Convert.ToInt32(await checkCmd.ExecuteScalarAsync());
                if (inUseCount > 0)
                {
                    TempData["ErrorMessage"] = isEn
                        ? "Cannot delete this unit because products are using it."
                        : "এই ইউনিটটি প্রোডাক্টে ব্যবহৃত হচ্ছে, তাই ডিলিট করা যাবে না।";
                    return RedirectToAction(nameof(Products));
                }

                using var cmd = conn.CreateCommand();
                cmd.BindByName = true;
                cmd.CommandText = @"
            DELETE FROM SAMIR.UNITS
            WHERE ID = :p_id";
                cmd.Parameters.Add(new OracleParameter("p_id", id));

                int rows = await cmd.ExecuteNonQueryAsync();
                TempData["SuccessMessage"] = rows > 0
                    ? (isEn ? "Unit deleted successfully." : "ইউনিট সফলভাবে ডিলিট হয়েছে।")
                    : (isEn ? "Unit not found." : "ইউনিট খুঁজে পাওয়া যায়নি।");
            }
            catch (OracleException ex) when (ex.Number == 2292)
            {
                TempData["ErrorMessage"] = isEn
                    ? "Cannot delete unit linked to existing products."
                    : "বিদ্যমান প্রোডাক্টের সাথে যুক্ত থাকায় ইউনিট ডিলিট করা যাচ্ছে না।";
            }
            catch (Exception)
            {
                TempData["ErrorMessage"] = isEn ? "Failed to delete unit." : "ইউনিট ডিলিট করতে সমস্যা হয়েছে।";
            }

            return RedirectToAction(nameof(Products));
        }
    }


}