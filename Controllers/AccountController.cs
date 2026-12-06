
using System.Security.Cryptography;
using System.Text;
using ARATDAR.Models;
using ARATDAR.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Oracle.ManagedDataAccess.Client;

namespace ARATDAR.Controllers
{
    public class AccountController : Controller
    {
        private readonly string _connectionString;
        private readonly IEmailOtpService _emailOtpService;

        public AccountController(
            IConfiguration configuration,
            IEmailOtpService emailOtpService)
        {
            _connectionString = configuration.GetConnectionString("OracleDbContext")
                ?? throw new InvalidOperationException(
                    "OracleDbContext connection string is missing.");

            _emailOtpService = emailOtpService;
        }

        // ==============================
        // REGISTER GET
        // ==============================
        [HttpGet]
        public async Task<IActionResult> Register()
        {
            ViewBag.Areas = await GetAreasAsync();
            return View(new RegisterViewModel());
        }

        // ==============================
        // REGISTER POST
        // ==============================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(RegisterViewModel model)
        {
            if (!ModelState.IsValid)
            {
                ViewBag.Areas = await GetAreasAsync();
                return View(model);
            }

            string normalizedEmail = model.Email.Trim().ToLowerInvariant();
            string normalizedPhone = model.Phone.Trim();

            string otpCode = RandomNumberGenerator
                .GetInt32(100000, 999999).ToString();

            DateTime otpExpiresAt = DateTime.Now.AddMinutes(10);
            string passwordHash = HashPassword(model.Password);

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            // Check existing email or phone
            using (var checkCmd = conn.CreateCommand())
            {
                checkCmd.BindByName = true;

                checkCmd.CommandText = @"
                    SELECT COUNT(1)
                    FROM SAMIR.USERS
                    WHERE LOWER(EMAIL) = :p_email
                       OR PHONE = :p_phone";

                checkCmd.Parameters.Add(
                    new OracleParameter("p_email", normalizedEmail));

                checkCmd.Parameters.Add(
                    new OracleParameter("p_phone", normalizedPhone));

                int exists = Convert.ToInt32(
                    await checkCmd.ExecuteScalarAsync());

                if (exists > 0)
                {
                    ModelState.AddModelError(
                        "",
                        "এই ইমেইল বা মোবাইল নম্বর দিয়ে ইতিমধ্যে অ্যাকাউন্ট রয়েছে।");

                    ViewBag.Areas = await GetAreasAsync();
                    return View(model);
                }
            }

            // Get BUYER Role ID
            int buyerRoleId;

            using (var roleCmd = conn.CreateCommand())
            {
                roleCmd.CommandText = @"
                    SELECT ID
                    FROM SAMIR.ROLES
                    WHERE CODE = 'BUYER'";

                var roleObj = await roleCmd.ExecuteScalarAsync();

                if (roleObj == null || roleObj == DBNull.Value)
                {
                    ModelState.AddModelError(
                        "",
                        "BUYER রোল ডাটাবেসে পাওয়া যায়নি।");

                    ViewBag.Areas = await GetAreasAsync();
                    return View(model);
                }

                buyerRoleId = Convert.ToInt32(roleObj);
            }

            // Insert User
            using (var insertCmd = conn.CreateCommand())
            {
                insertCmd.BindByName = true;

                insertCmd.CommandText = @"
                    INSERT INTO SAMIR.USERS
                    (
                        NAME_BN,
                        NAME_EN,
                        EMAIL,
                        PHONE,
                        PASSWORD_HASH,
                        ROLE_ID,
                        AREA_ID,
                        IS_AUTHORIZED,
                        IS_BLOCKED,
                        IS_EMAIL_VERIFIED,
                        OTP_CODE,
                        OTP_EXPIRES_AT,
                        POINTS
                    )
                    VALUES
                    (
                        :p_name_bn,
                        :p_name_en,
                        :p_email,
                        :p_phone,
                        :p_pass_hash,
                        :p_role_id,
                        :p_area_id,
                        0,
                        0,
                        0,
                        :p_otp_code,
                        :p_otp_expires,
                        0
                    )";

                insertCmd.Parameters.Add(
                    new OracleParameter(
                        "p_name_bn",
                        string.IsNullOrWhiteSpace(model.NameBn)
                            ? DBNull.Value
                            : model.NameBn.Trim()));

                insertCmd.Parameters.Add(
                    new OracleParameter("p_name_en", model.NameEn.Trim()));

                insertCmd.Parameters.Add(
                    new OracleParameter("p_email", normalizedEmail));

                insertCmd.Parameters.Add(
                    new OracleParameter("p_phone", normalizedPhone));

                insertCmd.Parameters.Add(
                    new OracleParameter("p_pass_hash", passwordHash));

                insertCmd.Parameters.Add(
                    new OracleParameter("p_role_id", buyerRoleId));

                insertCmd.Parameters.Add(
                    new OracleParameter("p_area_id", model.AreaId));

                insertCmd.Parameters.Add(
                    new OracleParameter("p_otp_code", otpCode));

                insertCmd.Parameters.Add(
                    new OracleParameter("p_otp_expires", otpExpiresAt));

                await insertCmd.ExecuteNonQueryAsync();
            }

            await _emailOtpService.SendOtpAsync(
                normalizedEmail,
                otpCode);

            TempData["OtpMessage"] =
                "আপনার ইমেইলে ৬ ডিজিটের OTP পাঠানো হয়েছে।";

            return RedirectToAction(
                nameof(VerifyOtp),
                new { email = normalizedEmail });
        }

        // ==============================
        // VERIFY OTP GET
        // ==============================
        [HttpGet]
        public IActionResult VerifyOtp(string email)
        {
            return View(new VerifyOtpViewModel
            {
                Email = email ?? string.Empty
            });
        }

        // ==============================
        // VERIFY OTP POST
        // ==============================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> VerifyOtp(
            VerifyOtpViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            string normalizedEmail =
                model.Email.Trim().ToLowerInvariant();

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            using var cmd = conn.CreateCommand();

            cmd.BindByName = true;

            cmd.CommandText = @"
                SELECT ID,
                       NAME_EN,
                       NAME_BN,
                       OTP_CODE,
                       OTP_EXPIRES_AT
                FROM SAMIR.USERS
                WHERE LOWER(EMAIL) = :p_email";

            cmd.Parameters.Add(
                new OracleParameter("p_email", normalizedEmail));

            using var reader = await cmd.ExecuteReaderAsync();

            if (!await reader.ReadAsync())
            {
                ModelState.AddModelError(
                    "",
                    "এই ইমেইলের কোনো ইউজার পাওয়া যায়নি।");

                return View(model);
            }

            long userId = Convert.ToInt64(reader["ID"]);

            string nameEn =
                reader["NAME_EN"]?.ToString() ?? "";

            string? nameBn =
                reader["NAME_BN"] == DBNull.Value
                    ? null
                    : reader["NAME_BN"]?.ToString();

            string? dbOtp =
                reader["OTP_CODE"] == DBNull.Value
                    ? null
                    : reader["OTP_CODE"]?.ToString();

            DateTime? expiresAt =
                reader["OTP_EXPIRES_AT"] == DBNull.Value
                    ? null
                    : Convert.ToDateTime(reader["OTP_EXPIRES_AT"]);

            if (string.IsNullOrEmpty(dbOtp) ||
                dbOtp != model.OtpCode.Trim())
            {
                ModelState.AddModelError(
                    "",
                    "ভুল OTP কোড দিয়েছেন।");

                return View(model);
            }

            if (!expiresAt.HasValue ||
                expiresAt.Value < DateTime.Now)
            {
                ModelState.AddModelError(
                    "",
                    "OTP কোডের মেয়াদ শেষ হয়ে গেছে। নতুন OTP পাঠান।");

                return View(model);
            }

            reader.Close();

            // Update email verification
            using var updateCmd = conn.CreateCommand();

            updateCmd.BindByName = true;

            updateCmd.CommandText = @"
                UPDATE SAMIR.USERS
                SET IS_EMAIL_VERIFIED = 1,
                    OTP_CODE = NULL,
                    OTP_EXPIRES_AT = NULL
                WHERE ID = :p_id";

            updateCmd.Parameters.Add(
                new OracleParameter("p_id", userId));

            await updateCmd.ExecuteNonQueryAsync();

            // Set Session
            HttpContext.Session.SetString(
                "UserId",
                userId.ToString());

            HttpContext.Session.SetString(
                "UserName",
                !string.IsNullOrWhiteSpace(nameBn)
                    ? nameBn!
                    : nameEn);

            HttpContext.Session.SetString(
                "RoleCode",
                "BUYER");

            HttpContext.Session.SetString(
                "RoleMode",
                "BUYER");

            return RedirectToAction("Index", "Home");
        }

        // ==============================
        // RESEND OTP
        // ==============================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResendOtp(string email)
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                return RedirectToAction(nameof(Register));
            }

            string normalizedEmail =
                email.Trim().ToLowerInvariant();

            string otpCode = RandomNumberGenerator
                .GetInt32(100000, 999999).ToString();

            DateTime otpExpiresAt = DateTime.Now.AddMinutes(10);

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            using var cmd = conn.CreateCommand();

            cmd.BindByName = true;

            cmd.CommandText = @"
                UPDATE SAMIR.USERS
                SET OTP_CODE = :p_otp,
                    OTP_EXPIRES_AT = :p_exp
                WHERE LOWER(EMAIL) = :p_email
                  AND IS_EMAIL_VERIFIED = 0";

            cmd.Parameters.Add(
                new OracleParameter("p_otp", otpCode));

            cmd.Parameters.Add(
                new OracleParameter("p_exp", otpExpiresAt));

            cmd.Parameters.Add(
                new OracleParameter("p_email", normalizedEmail));

            int rows = await cmd.ExecuteNonQueryAsync();

            if (rows > 0)
            {
                await _emailOtpService.SendOtpAsync(
                    normalizedEmail,
                    otpCode);

                TempData["OtpMessage"] =
                    "নতুন OTP আপনার ইমেইলে পাঠানো হয়েছে।";
            }

            return RedirectToAction(
                nameof(VerifyOtp),
                new { email = normalizedEmail });
        }

        // ==============================
        // LOGIN GET
        // ==============================
        [HttpGet]
        public IActionResult Login(string? role = null)
        {
            ViewBag.RequestedRole = role;
            return View(new LoginViewModel());
        }

        // ==============================
        // LOGIN POST
        // ==============================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(
            LoginViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            string loginInput = model.LoginId.Trim();
            string loginLower = loginInput.ToLowerInvariant();

            string passwordHash = HashPassword(model.Password);

            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync();

            using var cmd = conn.CreateCommand();

            cmd.BindByName = true;

            cmd.CommandText = @"
                SELECT U.ID,
                       U.NAME_EN,
                       U.NAME_BN,
                       U.EMAIL,
                       U.PASSWORD_HASH,
                       U.IS_BLOCKED,
                       U.IS_EMAIL_VERIFIED,
                       R.CODE AS ROLE_CODE
                FROM SAMIR.USERS U
                INNER JOIN SAMIR.ROLES R
                    ON U.ROLE_ID = R.ID
                WHERE LOWER(U.EMAIL) = :p_email
                   OR U.PHONE = :p_phone";

            cmd.Parameters.Add(
                new OracleParameter("p_email", loginLower));

            cmd.Parameters.Add(
                new OracleParameter("p_phone", loginInput));

            using var reader = await cmd.ExecuteReaderAsync();

            if (!await reader.ReadAsync())
            {
                ModelState.AddModelError(
                    "",
                    "ইমেইল/ফোন অথবা পাসওয়ার্ড সঠিক নয়।");

                return View(model);
            }

            string dbHash =
                reader["PASSWORD_HASH"]?.ToString() ?? "";

            if (dbHash != passwordHash)
            {
                ModelState.AddModelError(
                    "",
                    "ইমেইল/ফোন অথবা পাসওয়ার্ড সঠিক নয়।");

                return View(model);
            }

            int isBlocked =
                reader["IS_BLOCKED"] == DBNull.Value
                    ? 0
                    : Convert.ToInt32(reader["IS_BLOCKED"]);

            if (isBlocked == 1)
            {
                ModelState.AddModelError(
                    "",
                    "আপনার অ্যাকাউন্টটি ব্লক করা হয়েছে।");

                return View(model);
            }

            string roleCode =
                reader["ROLE_CODE"]?.ToString() ?? "BUYER";

            int isEmailVerified =
                reader["IS_EMAIL_VERIFIED"] == DBNull.Value
                    ? 0
                    : Convert.ToInt32(reader["IS_EMAIL_VERIFIED"]);

            string? email =
                reader["EMAIL"] == DBNull.Value
                    ? null
                    : reader["EMAIL"]?.ToString();

            // BUYER Email OTP Verification
            if (roleCode == "BUYER" &&
                isEmailVerified == 0 &&
                !string.IsNullOrWhiteSpace(email))
            {
                long pendingUserId =
                    Convert.ToInt64(reader["ID"]);

                reader.Close();

                string otpCode = RandomNumberGenerator
                    .GetInt32(100000, 999999).ToString();

                DateTime otpExpiresAt =
                    DateTime.Now.AddMinutes(10);

                using var otpCmd = conn.CreateCommand();

                otpCmd.BindByName = true;

                otpCmd.CommandText = @"
                    UPDATE SAMIR.USERS
                    SET OTP_CODE = :p_otp,
                        OTP_EXPIRES_AT = :p_exp
                    WHERE ID = :p_id";

                otpCmd.Parameters.Add(
                    new OracleParameter("p_otp", otpCode));

                otpCmd.Parameters.Add(
                    new OracleParameter("p_exp", otpExpiresAt));

                otpCmd.Parameters.Add(
                    new OracleParameter("p_id", pendingUserId));

                await otpCmd.ExecuteNonQueryAsync();

                await _emailOtpService.SendOtpAsync(
                    email!,
                    otpCode);

                TempData["OtpMessage"] =
                    "আপনার ইমেইল এখনো ভেরিফাইড নয়। নতুন OTP পাঠানো হয়েছে।";

                return RedirectToAction(
                    nameof(VerifyOtp),
                    new { email = email });
            }

            // Get User Information
            long userId = Convert.ToInt64(reader["ID"]);

            string nameEn =
                reader["NAME_EN"]?.ToString() ?? "";

            string? nameBn =
                reader["NAME_BN"] == DBNull.Value
                    ? null
                    : reader["NAME_BN"]?.ToString();

            reader.Close();

            // Set Session
            HttpContext.Session.SetString(
                "UserId",
                userId.ToString());

            HttpContext.Session.SetString(
                "UserName",
                !string.IsNullOrWhiteSpace(nameBn)
                    ? nameBn!
                    : nameEn);

            HttpContext.Session.SetString(
                "RoleCode",
                roleCode);

            HttpContext.Session.SetString(
                "RoleMode",
                (roleCode == "ADMIN" || roleCode == "STAFF")
                    ? "STAFF"
                    : "BUYER");

            // ==============================
            // ROLE BASED REDIRECTION
            // ==============================

            if (roleCode == "ADMIN" || roleCode == "STAFF")
            {
                return RedirectToAction(
                    "Dashboard",
                    "Admin");
            }

            return RedirectToAction(
                "Index",
                "Home");
        }

        // ==============================
        // LOGOUT
        // ==============================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Logout()
        {
            HttpContext.Session.Clear();

            return RedirectToAction(
                "Index",
                "Home");
        }

        // ==============================
        // GET AREAS
        // ==============================
        private async Task<List<SelectListItem>> GetAreasAsync()
        {
            var list = new List<SelectListItem>();

            try
            {
                using var conn = new OracleConnection(_connectionString);
                await conn.OpenAsync();

                using var cmd = conn.CreateCommand();

                cmd.CommandText = @"
                    SELECT ID,
                           NAME_BN,
                           NAME_EN,
                           IS_INSIDE_DHAKA
                    FROM SAMIR.AREAS
                    ORDER BY IS_INSIDE_DHAKA DESC,
                             NAME_EN ASC";

                using var reader = await cmd.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    string id =
                        reader["ID"]?.ToString() ?? "";

                    string nameBn =
                        reader["NAME_BN"] == DBNull.Value
                            ? ""
                            : reader["NAME_BN"]?.ToString() ?? "";

                    string nameEn =
                        reader["NAME_EN"]?.ToString() ?? "";

                    int isInsideDhaka =
                        reader["IS_INSIDE_DHAKA"] == DBNull.Value
                            ? 1
                            : Convert.ToInt32(
                                reader["IS_INSIDE_DHAKA"]);

                    string zoneTag =
                        isInsideDhaka == 1
                            ? "[ঢাকার ভেতরে]"
                            : "[ঢাকার বাইরে]";

                    string baseName =
                        string.IsNullOrWhiteSpace(nameBn)
                            ? nameEn
                            : $"{nameBn} ({nameEn})";

                    list.Add(new SelectListItem
                    {
                        Value = id,
                        Text = $"{baseName} {zoneTag}"
                    });
                }
            }
            catch (Exception ex)
            {
                ModelState.AddModelError(
                    "",
                    $"এরিয়া লোড করা যায়নি: {ex.Message}");
            }

            return list;
        }

        // ==============================
        // PASSWORD HASH
        // ==============================
        private static string HashPassword(string password)
        {
            byte[] bytes = SHA256.HashData(
                Encoding.UTF8.GetBytes(password));

            return Convert.ToHexString(bytes);
        }
    }
}
