using System.Diagnostics;
using ARATDAR.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Oracle.ManagedDataAccess.Client;

namespace ARATDAR.Controllers
{
    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;
        private readonly string _connectionString;

        public HomeController(ILogger<HomeController> logger, IConfiguration configuration)
        {
            _logger = logger;
            _connectionString = configuration.GetConnectionString("OracleDbContext")
                ?? throw new InvalidOperationException("Connection string 'OracleDbContext' is not configured.");
        }

        public async Task<IActionResult> Index()
        {
            var products = new List<ProductListRowViewModel>();

            try
            {
                using var conn = new OracleConnection(_connectionString);
                await conn.OpenAsync();

                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    SELECT P.NAME_BN,
                           P.NAME_EN,
                           P.CATEGORY_ID,
                           NVL(C.NAME_BN, C.NAME_EN) AS CAT_NAME,
                           P.UNIT_ID,
                           NVL(U.NAME_BN, U.NAME_EN) AS UNIT_BN,
                           NVL(U.NAME_EN, U.NAME_BN) AS UNIT_EN,
                           NVL(P.PRICE, 0) AS PRICE,
                           NVL(P.STOCK, 0) AS STOCK,
                           NVL(P.IS_ACTIVE, 1) AS IS_ACTIVE,
                           NVL(P.CLICK_COUNT, 0) AS CLICK_COUNT,
                           (
                               SELECT PI.IMAGE_PATH
                               FROM (
                                   SELECT IMG.IMAGE_PATH, IMG.PRODUCT_ID
                                   FROM SAMIR.PRODUCT_IMAGES IMG
                                   ORDER BY NVL(IMG.IS_PRIMARY, 0) DESC, IMG.ID DESC
                               ) PI
                               WHERE PI.PRODUCT_ID = (
                                   SELECT COUNT(*)
                                   FROM SAMIR.PRODUCTS P2
                                   WHERE P2.ROWID <= P.ROWID
                               )
                               AND ROWNUM = 1
                           ) AS PRIMARY_IMG
                    FROM SAMIR.PRODUCTS P
                    LEFT JOIN SAMIR.CATEGORIES C ON P.CATEGORY_ID = C.ID
                    LEFT JOIN SAMIR.UNITS U ON P.UNIT_ID = U.ID
                    WHERE NVL(P.IS_ACTIVE, 1) = 1";

                using var r = await cmd.ExecuteReaderAsync();
                long rowCounter = 1;
                while (await r.ReadAsync())
                {
                    products.Add(new ProductListRowViewModel
                    {
                        Id = rowCounter++,
                        NameBn = r["NAME_BN"] == DBNull.Value ? "" : r["NAME_BN"].ToString()!,
                        NameEn = r["NAME_EN"] == DBNull.Value ? "" : r["NAME_EN"].ToString()!,
                        CategoryId = r["CATEGORY_ID"] == DBNull.Value ? 0 : Convert.ToInt32(r["CATEGORY_ID"]),
                        CategoryName = r["CAT_NAME"] == DBNull.Value ? "—" : r["CAT_NAME"].ToString()!,
                        UnitId = r["UNIT_ID"] == DBNull.Value ? null : Convert.ToInt32(r["UNIT_ID"]),
                        UnitNameBn = r["UNIT_BN"] == DBNull.Value ? "কেজি" : r["UNIT_BN"].ToString()!,
                        UnitNameEn = r["UNIT_EN"] == DBNull.Value ? "kg" : r["UNIT_EN"].ToString()!,
                        Price = r["PRICE"] == DBNull.Value ? 0m : Convert.ToDecimal(r["PRICE"]),
                        Stock = r["STOCK"] == DBNull.Value ? 0 : Convert.ToInt32(r["STOCK"]),
                        IsActive = r["IS_ACTIVE"] == DBNull.Value ? 1 : Convert.ToInt32(r["IS_ACTIVE"]),
                        ClickCount = r["CLICK_COUNT"] == DBNull.Value ? 0L : Convert.ToInt64(r["CLICK_COUNT"]),
                        PrimaryImagePath = r["PRIMARY_IMG"] == DBNull.Value ? null : r["PRIMARY_IMG"].ToString()
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading products on Home/Index");
                ViewBag.DbError = ex.ToString();
            }

            return View(products);
        }

        public async Task<IActionResult> ProductDetails(long id, int qty = 1)
        {
            var vm = new ProductDetailsViewModel
            {
                Quantity = qty < 1 ? 1 : qty
            };

            try
            {
                using var conn = new OracleConnection(_connectionString);
                await conn.OpenAsync();

                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    SELECT P.NAME_BN,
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
                    WHERE NVL(P.IS_ACTIVE, 1) = 1";

                using var r = await cmd.ExecuteReaderAsync();
                long rowCounter = 1;
                bool found = false;

                while (await r.ReadAsync())
                {
                    long currentId = rowCounter++;
                    if (currentId == id)
                    {
                        vm.Product = new ProductListRowViewModel
                        {
                            Id = currentId,
                            NameBn = r["NAME_BN"] == DBNull.Value ? "" : r["NAME_BN"].ToString()!,
                            NameEn = r["NAME_EN"] == DBNull.Value ? "" : r["NAME_EN"].ToString()!,
                            CategoryId = r["CATEGORY_ID"] == DBNull.Value ? 0 : Convert.ToInt32(r["CATEGORY_ID"]),
                            CategoryName = r["CAT_NAME"] == DBNull.Value ? "—" : r["CAT_NAME"].ToString()!,
                            UnitId = r["UNIT_ID"] == DBNull.Value ? null : Convert.ToInt32(r["UNIT_ID"]),
                            UnitNameBn = r["UNIT_BN"] == DBNull.Value ? "কেজি" : r["UNIT_BN"].ToString()!,
                            UnitNameEn = r["UNIT_EN"] == DBNull.Value ? "kg" : r["UNIT_EN"].ToString()!,
                            Price = r["PRICE"] == DBNull.Value ? 0m : Convert.ToDecimal(r["PRICE"]),
                            Stock = r["STOCK"] == DBNull.Value ? 0 : Convert.ToInt32(r["STOCK"]),
                            IsActive = r["IS_ACTIVE"] == DBNull.Value ? 1 : Convert.ToInt32(r["IS_ACTIVE"]),
                            ClickCount = r["CLICK_COUNT"] == DBNull.Value ? 0L : Convert.ToInt64(r["CLICK_COUNT"])
                        };
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    return RedirectToAction(nameof(Index));
                }

                using var imgCmd = conn.CreateCommand();
                imgCmd.BindByName = true;
                imgCmd.CommandText = @"
                    SELECT IMAGE_PATH
                    FROM SAMIR.PRODUCT_IMAGES
                    WHERE PRODUCT_ID = :p_pid
                    ORDER BY NVL(IS_PRIMARY, 0) DESC, ID DESC";
                imgCmd.Parameters.Add(new OracleParameter("p_pid", id));

                using var imgReader = await imgCmd.ExecuteReaderAsync();
                while (await imgReader.ReadAsync())
                {
                    if (imgReader["IMAGE_PATH"] != DBNull.Value)
                    {
                        string path = imgReader["IMAGE_PATH"].ToString()!;
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            vm.Images.Add(path);
                        }
                    }
                }

                vm.Product.PrimaryImagePath = vm.Images.FirstOrDefault();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading product details for {ProductId}", id);
                TempData["ErrorMessage"] = "প্রোডাক্টের বিস্তারিত তথ্য লোড করতে সমস্যা হয়েছে।";
                return RedirectToAction(nameof(Index));
            }

            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PlaceOrder(long productId, int quantity, string customerName, string customerPhone, string deliveryAddress)
        {
            bool isEn = (HttpContext.Session.GetString("Lang") ?? "BN").ToUpperInvariant() == "EN";

            if (quantity < 1 || string.IsNullOrWhiteSpace(customerName) || string.IsNullOrWhiteSpace(customerPhone) || string.IsNullOrWhiteSpace(deliveryAddress))
            {
                TempData["ErrorMessage"] = isEn
                    ? "Please fill in your name, phone, address, and a valid quantity."
                    : "অনুগ্রহ করে আপনার নাম, ফোন নম্বর, ঠিকানা এবং সঠিক পরিমাণ দিন।";
                return RedirectToAction(nameof(ProductDetails), new { id = productId, qty = quantity < 1 ? 1 : quantity });
            }

            try
            {
                using var conn = new OracleConnection(_connectionString);
                await conn.OpenAsync();

                using var checkCmd = conn.CreateCommand();
                checkCmd.CommandText = @"
                    SELECT NVL(PRICE, 0) AS PRICE, NVL(STOCK, 0) AS STOCK
                    FROM SAMIR.PRODUCTS
                    WHERE NVL(IS_ACTIVE, 1) = 1";

                decimal unitPrice = 0m;
                int currentStock = 0;
                long rowCounter = 1;
                bool found = false;

                using (var r = await checkCmd.ExecuteReaderAsync())
                {
                    while (await r.ReadAsync())
                    {
                        if (rowCounter++ == productId)
                        {
                            unitPrice = Convert.ToDecimal(r["PRICE"]);
                            currentStock = Convert.ToInt32(r["STOCK"]);
                            found = true;
                            break;
                        }
                    }
                }

                if (!found)
                {
                    TempData["ErrorMessage"] = isEn ? "Product not found." : "প্রোডাক্টটি খুঁজে পাওয়া যায়নি।";
                    return RedirectToAction(nameof(Index));
                }

                if (quantity > currentStock)
                {
                    TempData["ErrorMessage"] = isEn
                        ? $"Requested quantity exceeds available stock ({currentStock})."
                        : $"আপনার কাঙ্ক্ষিত পরিমাণ বর্তমান স্টক ({currentStock})-এর চেয়ে বেশি।";
                    return RedirectToAction(nameof(ProductDetails), new { id = productId, qty = quantity });
                }

                using var updCmd = conn.CreateCommand();
                updCmd.BindByName = true;
                updCmd.CommandText = @"
                    UPDATE SAMIR.PRODUCTS
                    SET STOCK = STOCK - :p_qty
                    WHERE NVL(IS_ACTIVE, 1) = 1
                      AND (SELECT COUNT(*) FROM SAMIR.PRODUCTS P2 WHERE P2.ROWID <= SAMIR.PRODUCTS.ROWID) = :p_row_id";
                updCmd.Parameters.Add(new OracleParameter("p_qty", quantity));
                updCmd.Parameters.Add(new OracleParameter("p_row_id", productId));
                await updCmd.ExecuteNonQueryAsync();

                decimal totalAmount = unitPrice * quantity;
                TempData["SuccessMessage"] = isEn
                    ? $"Order placed for {customerName}! Quantity: {quantity}, Total: ৳{totalAmount:0.##}."
                    : $"{customerName}, আপনার অর্ডারটি সফলভাবে গ্রহণ করা হয়েছে! পরিমাণ: {quantity}, মোট মূল্য: ৳{totalAmount:0.##}।";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error placing order for product {ProductId}", productId);
                TempData["ErrorMessage"] = isEn
                    ? "Could not complete your order. Please try again."
                    : "অর্ডার সম্পন্ন করা যায়নি, আবার চেষ্টা করুন।";
            }

            return RedirectToAction(nameof(ProductDetails), new { id = productId, qty = 1 });
        }

        public IActionResult Privacy() => View();

        public IActionResult ChangeLanguage(string lang, string returnUrl)
        {
            HttpContext.Session.SetString("Lang", lang == "EN" ? "EN" : "BN");
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                return Redirect(returnUrl);
            return RedirectToAction("Index", "Home");
        }

        public IActionResult SwitchMode(string mode, string returnUrl)
        {
            bool isStaff = (mode == "STAFF");
            HttpContext.Session.SetString("RoleMode", isStaff ? "STAFF" : "BUYER");
            if (isStaff && string.IsNullOrEmpty(HttpContext.Session.GetString("UserId")))
                return RedirectToAction("Login", "Account", new { role = "STAFF" });
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                return Redirect(returnUrl);
            return RedirectToAction("Index", "Home");
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}