using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text;
using System.Threading;
using CafeCashier.Data;

namespace CafeCashier.Services
{
    /// <summary>
    /// Serves the phone/till web page and the small JSON API it talks to.
    /// Everything stays on the shop network; the data file never leaves this machine.
    /// </summary>
    public static class NetServer
    {
        public const int DefaultPort = 8787;
        private static HttpListener _listener;
        private static Thread _worker;
        private static volatile bool _running;
        private static string _page;

        public static bool Running { get { return _running; } }
        public static int Port { get; private set; }
        public static string LastError { get; private set; }
        public static string BaseUrl { get; private set; }

        public static bool Enabled { get { return SettingsRepo.GetInt("server_enabled", 0) == 1; } }
        public static int SavedPort { get { return SettingsRepo.GetInt("server_port", DefaultPort); } }

        public static string Token()
        {
            var token = SettingsRepo.Get("server_token", "");
            if (string.IsNullOrWhiteSpace(token))
            {
                var rnd = new Random(Environment.TickCount);
                token = rnd.Next(100000, 999999).ToString();
                SettingsRepo.Set("server_token", token);
            }
            return token;
        }

        public static string LanAddress()
        {
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var addr in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                        var text = addr.Address.ToString();
                        if (text.StartsWith("169.254.")) continue;
                        return text;
                    }
                }
            }
            catch { }
            return "127.0.0.1";
        }

        public static string AddressText()
        {
            var port = Running ? Port : SavedPort;
            return "http://" + LanAddress() + ":" + port;
        }

        public static bool Start(int port)
        {
            if (_running) return true;
            LastError = null;
            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add("http://+:" + port + "/");
                _listener.Start();
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                try { if (_listener != null) _listener.Close(); } catch { }
                _listener = null;
                if (TryGrantAccess(port))
                {
                    try
                    {
                        _listener = new HttpListener();
                        _listener.Prefixes.Add("http://+:" + port + "/");
                        _listener.Start();
                        LastError = null;
                    }
                    catch (Exception again)
                    {
                        LastError = again.Message;
                        try { if (_listener != null) _listener.Close(); } catch { }
                        _listener = null;
                        _running = false;
                        return false;
                    }
                }
                else
                {
                    _running = false;
                    return false;
                }
            }

            Port = port;
            BaseUrl = "http://" + LanAddress() + ":" + port;
            _running = true;
            _worker = new Thread(Loop);
            _worker.IsBackground = true;
            _worker.Name = "CafeCashierNet";
            _worker.Start();
            return true;
        }


        /// <summary>
        /// One-time elevated setup: reserve the port for the current user and open the
        /// firewall for the shop's private network. Windows asks for permission once.
        /// </summary>
        private static bool TryGrantAccess(int port)
        {
            try
            {
                var user = Environment.UserDomainName + "\\" + Environment.UserName;
                var args = "/c netsh http add urlacl url=http://+:" + port + "/ user=\"" + user + "\" " +
                           "& netsh advfirewall firewall add rule name=\"CafeCashier " + port + "\" dir=in action=allow protocol=TCP localport=" + port + " profile=private,domain";
                var psi = new ProcessStartInfo("cmd.exe", args)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                var proc = Process.Start(psi);
                if (proc == null) return false;
                proc.WaitForExit(30000);
                return proc.ExitCode == 0;
            }
            catch { return false; }
        }

        public static void Stop()
        {
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch { }
            try { if (_listener != null) _listener.Close(); } catch { }
            _listener = null;
        }

        private static void Loop()
        {
            while (_running)
            {
                HttpListenerContext ctx = null;
                try { ctx = _listener.GetContext(); }
                catch { if (!_running) return; continue; }
                ThreadPool.QueueUserWorkItem(delegate { Handle(ctx); });
            }
        }

        private static void Handle(HttpListenerContext ctx)
        {
            var response = new Dictionary<string, object>();
            var status = 200;
            try
            {
                var path = (ctx.Request.Url.AbsolutePath ?? "/").ToLowerInvariant();

                if (path == "/" || path == "/index.html")
                {
                    WriteText(ctx, 200, "text/html; charset=utf-8", Page());
                    return;
                }
                if (path == "/favicon.ico")
                {
                    ctx.Response.StatusCode = 204;
                    ctx.Response.Close();
                    return;
                }

                if (path == "/api/ping")
                {
                    response["ok"] = true;
                    response["app"] = "CafeCashier";
                    response["version"] = UpdateChecker.CurrentVersion;
                }
                else if (path == "/api/pair")
                {
                    status = Pair(ReadBody(ctx), response);
                }
                else
                {
                    var device = ctx.Request.Headers["X-Device"];
                    if (string.IsNullOrEmpty(device)) device = ctx.Request.QueryString["d"];
                    var user = NetDevices.Resolve(device);
                    if (user == null)
                    {
                        status = 401;
                        response["ok"] = false;
                        response["error"] = "الجهاز غير مربوط. اربطه من شاشة الإعدادات برمز الربط واسم المستخدم والرقم السري.";
                    }
                    else
                    {
                        var body = ReadBody(ctx);
                        status = Dispatch(path, body, response, user);
                    }
                }
            }
            catch (ApiError apiError)
            {
                status = apiError.Status;
                response.Clear();
                response["ok"] = false;
                response["error"] = apiError.Message;
            }
            catch (Exception ex)
            {
                status = 500;
                response.Clear();
                response["ok"] = false;
                response["error"] = ex.Message;
            }

            try
            {
                WriteText(ctx, status, "application/json; charset=utf-8", Json.Serialize(response));
            }
            catch { try { ctx.Response.Abort(); } catch { } }
        }

        private static int Dispatch(string path, Dictionary<string, object> body, Dictionary<string, object> response, User user)
        {
            var required = RequiredPermission(path);
            if (required == null)
            {
                response["ok"] = false;
                response["error"] = "المسار غير معروف: " + path;
                return 404;
            }
            if (!UserRepo.Can(user, required))
            {
                response["ok"] = false;
                response["error"] = "لا تملك صلاحية هذا الإجراء: " + Permissions.Label(required);
                return 403;
            }

            response["ok"] = true;
            switch (path)
            {
                case "/api/bootstrap":
                    response["data"] = Bootstrap();
                    return 200;

                case "/api/table":
                    response["data"] = TableDetail(Str(body, "table"));
                    return 200;

                case "/api/kitchen":
                    return Kitchen(response);

                case "/api/kitchen/state":
                    return Mutate(body, delegate
                    {
                        KitchenRepo.SetState(Str(body, "line"), Str(body, "state"));
                    }, response);

                case "/api/order/add":
                    return Mutate(body, delegate
                    {
                        var itemId = Str(body, "item");
                        var item = ItemRepo.All(true).Find(delegate (MenuItem m) { return m.Id == itemId; });
                        if (item == null) throw new InvalidOperationException("الصنف غير موجود");
                        var shift = RequireShift();
                        OrderRepo.Add(Str(body, "table"), item.Id, item.Name, item.Price, Dec(body, "qty", 1m), Str(body, "notes"), shift.ShiftId);
                    }, response);

                case "/api/order/qty":
                    return Mutate(body, delegate
                    {
                        var qty = Dec(body, "qty", 0m);
                        if (qty <= 0m) OrderRepo.Remove(Str(body, "line"));
                        else OrderRepo.SetQuantity(Str(body, "line"), qty);
                    }, response);

                case "/api/order/remove":
                    return Mutate(body, delegate { OrderRepo.Remove(Str(body, "line")); }, response);

                case "/api/order/notes":
                    return Mutate(body, delegate { OrderRepo.SetNotes(Str(body, "line"), Str(body, "notes")); }, response);

                case "/api/table/customer":
                    return Mutate(body, delegate { TableRepo.SetCustomer(Str(body, "table"), Str(body, "name")); }, response);

                case "/api/rental/start":
                    return Mutate(body, delegate
                    {
                        var shift = RequireShift();
                        RentalRepo.Start(Str(body, "table"), Str(body, "type"), shift.ShiftId);
                    }, response);

                case "/api/rental/addtime":
                    return Mutate(body, delegate { RentalRepo.AddTime(Str(body, "table"), Str(body, "kind")); }, response);

                case "/api/rental/cancel":
                    return Mutate(body, delegate { RentalRepo.Cancel(Str(body, "table")); }, response);

                case "/api/table/settle":
                    return Settle(body, response, user);

                case "/api/shift/open":
                    return Mutate(body, delegate { ShiftRepo.Open(Str(body, "cashier"), Dec(body, "cash", 0m)); }, response);

                case "/api/shift/close":
                    return Mutate(body, delegate { ShiftRepo.Close(RequireShift().ShiftId, Dec(body, "counted", 0m)); }, response);
            }

            response["ok"] = false;
            response["error"] = "المسار غير معروف: " + path;
            return 404;
        }

        private static int Settle(Dictionary<string, object> body, Dictionary<string, object> response, User user)
        {
            var table = Str(body, "table");
            var method = Str(body, "method");
            if (string.IsNullOrEmpty(method)) method = "cash";
            if (method != "cash" && method != "transfer") throw new ApiError(400, "طريقة الدفع غير معروفة.");
            var discount = Dec(body, "discount", 0m);
            var expected = Dec(body, "expectTotal", -1m);

            ReceiptModel receipt = null;
            var applied = Mutate(body, delegate
            {
                var shift = RequireShift();
                if (expected < 0m) throw new ApiError(400, "لم تُرسل قيمة الفاتورة المتوقعة من الشاشة.");
                var subtotal = OrderRepo.Total(table);
                if (Math.Abs(expected - subtotal) > 0.005m)
                    throw new ApiError(409, "الترابيزة اتغيرت من جهاز آخر. حدّث الشاشة ثم أعد المحاولة.");
                if (discount < 0m) throw new ApiError(400, "الخصم لا يكون بالسالب.");
                var maxPercent = SettingsRepo.GetDecimal("max_discount_percent", 20m);
                var maxAllowed = Math.Round(subtotal * maxPercent / 100m, 2);
                if (discount > maxAllowed)
                    throw new ApiError(400, "الخصم أكبر من المسموح (" + maxPercent.ToString("0.##") + "% = " + Money.Format(maxAllowed) + ").");
                if (discount > 0m && !CanDiscount(user)) throw new ApiError(403, "لا تملك صلاحية الخصم على الفاتورة.");
                receipt = SaleRepo.Settle(table, method, discount, shift, user != null && !string.IsNullOrEmpty(user.Name) ? user.Name : shift.CashierName);
            }, response);

            if (receipt != null) response["receipt"] = ReceiptJson(receipt);
            return applied;
        }

        private static bool CanDiscount(User user)
        {
            if (user == null) return false;
            if (string.Equals(user.Role, UserRepo.Manager, StringComparison.OrdinalIgnoreCase)) return true;
            return UserRepo.Can(user, Permissions.Discount);
        }

        private static int Pair(Dictionary<string, object> body, Dictionary<string, object> response)
        {
            User user;
            string error;
            var token = NetDevices.Pair(Str(body, "code"), Str(body, "username"), Str(body, "pin"), Str(body, "device"), out user, out error);
            if (token == null)
            {
                response["ok"] = false;
                response["error"] = error;
                return 403;
            }
            response["ok"] = true;
            response["device"] = token;
            var info = new Dictionary<string, object>();
            info["name"] = user.Name;
            info["role"] = user.Role;
            info["canSettle"] = UserRepo.Can(user, Permissions.Tables);
            info["canDiscount"] = CanDiscount(user);
            response["user"] = info;
            return 200;
        }

        /// <summary>The kitchen board over the LAN: open lines, oldest first, with their state.</summary>
        private static int Kitchen(Dictionary<string, object> response)
        {
            var rows = new List<Dictionary<string, object>>();
            foreach (var line in KitchenRepo.Open())
            {
                var row = new Dictionary<string, object>();
                row["id"] = line.Id;
                row["table"] = line.TableName;
                row["item"] = line.ItemName;
                row["qty"] = line.Quantity;
                row["notes"] = line.Notes ?? "";
                row["state"] = line.State;
                row["age"] = line.AgeMinutes;
                rows.Add(row);
            }
            response["data"] = rows;
            response["new_count"] = KitchenRepo.NewCount();
            return 200;
        }

        private static string RequiredPermission(string path)
        {
            switch (path)
            {
                case "/api/bootstrap":
                case "/api/table":
                case "/api/order/add":
                case "/api/order/qty":
                case "/api/order/remove":
                case "/api/order/notes":
                case "/api/table/customer":
                case "/api/rental/start":
                case "/api/rental/addtime":
                case "/api/rental/cancel":
                case "/api/table/settle":
                    return Permissions.Tables;
                case "/api/kitchen":
                case "/api/kitchen/state":
                    return Permissions.Tables;
                case "/api/shift/open":
                case "/api/shift/close":
                    return Permissions.Shift;
                default:
                    return null;
            }
        }

        private static int Mutate(Dictionary<string, object> body, Action work, Dictionary<string, object> response)
        {
            var cid = Str(body, "cid");
            if (!string.IsNullOrEmpty(cid))
            {
                var fresh = Db.Exec("INSERT OR IGNORE INTO net_ops(cid, at) VALUES(@p0, @p1)", cid, DateTime.Now);
                if (fresh == 0)
                {
                    response["dup"] = true;
                    response["data"] = Bootstrap();
                    return 200;
                }
                try
                {
                    work();
                }
                catch
                {
                    try { Db.Exec("DELETE FROM net_ops WHERE cid = @p0", cid); } catch { }
                    throw;
                }
            }
            else
            {
                work();
            }
            response["data"] = Bootstrap();
            return 200;
        }

        private static Shift RequireShift()
        {
            var shift = ShiftRepo.Active();
            if (shift == null) throw new InvalidOperationException("لا توجد وردية مفتوحة. افتح الوردية أولاً.");
            return shift;
        }

        private static Dictionary<string, object> Bootstrap()
        {
            var result = new Dictionary<string, object>();
            result["cafe"] = SettingsRepo.CafeName;
            result["currency"] = SettingsRepo.Get("currency", "ج.م");
            result["serverTime"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

            var shift = ShiftRepo.Active();
            if (shift == null) result["shift"] = null;
            else
            {
                var row = new Dictionary<string, object>();
                row["id"] = shift.ShiftId;
                row["cashier"] = shift.CashierName;
                row["start"] = shift.StartTime.ToString("yyyy-MM-dd HH:mm:ss");
                row["startCash"] = shift.StartCash;
                result["shift"] = row;
            }

            var tables = new List<object>();
            foreach (var st in TableRepo.Statuses())
            {
                var row = new Dictionary<string, object>();
                row["id"] = st.Table.Id;
                row["name"] = st.Table.Name;
                row["type"] = st.Table.Type;
                row["section"] = st.Table.Section;
                row["capacity"] = st.Table.Capacity;
                row["occupied"] = st.IsOccupied;
                row["total"] = st.OrdersTotal;
                row["count"] = st.OrderCount;
                row["customer"] = st.CustomerName;
                if (st.ActiveRental != null)
                {
                    var rental = new Dictionary<string, object>();
                    rental["type"] = st.ActiveRental.RentalType;
                    rental["started"] = st.ActiveRental.StartTime.ToString("yyyy-MM-dd HH:mm:ss");
                    rental["duration"] = st.ActiveRental.DurationSeconds;
                    rental["price"] = st.ActiveRental.Price;
                    rental["open"] = st.ActiveRental.IsOpenMode;
                    row["rental"] = rental;
                }
                tables.Add(row);
            }
            result["tables"] = tables;

            var items = new List<object>();
            var categories = new List<string>();
            foreach (var item in ItemRepo.All(true))
            {
                var row = new Dictionary<string, object>();
                row["id"] = item.Id;
                row["name"] = item.Name;
                row["price"] = item.Price;
                row["category"] = item.Category ?? "";
                items.Add(row);
                var cat = string.IsNullOrEmpty(item.Category) ? "أخرى" : item.Category;
                if (!categories.Contains(cat)) categories.Add(cat);
            }
            result["items"] = items;
            result["categories"] = categories;
            return result;
        }

        private static Dictionary<string, object> TableDetail(string tableId)
        {
            var result = new Dictionary<string, object>();
            var table = TableRepo.Get(tableId);
            if (table == null) throw new InvalidOperationException("الترابيزة غير موجودة");

            result["id"] = table.Id;
            result["name"] = table.Name;
            result["type"] = table.Type;
            result["customer"] = table.CustomerName;
            result["total"] = OrderRepo.Total(tableId);

            var lines = new List<object>();
            foreach (var line in OrderRepo.ForTable(tableId))
            {
                var row = new Dictionary<string, object>();
                row["id"] = line.Id;
                row["name"] = line.ItemName;
                row["price"] = line.Price;
                row["qty"] = line.Quantity;
                row["notes"] = line.Notes ?? "";
                row["total"] = line.LineTotal;
                lines.Add(row);
            }
            result["lines"] = lines;

            var rental = RentalRepo.Active(tableId);
            if (rental != null)
            {
                var r = new Dictionary<string, object>();
                r["type"] = rental.RentalType;
                r["started"] = rental.StartTime.ToString("yyyy-MM-dd HH:mm:ss");
                r["duration"] = rental.DurationSeconds;
                r["price"] = rental.Price;
                r["open"] = rental.IsOpenMode;
                result["rental"] = r;
            }
            return result;
        }

        private static Dictionary<string, object> ReceiptJson(ReceiptModel receipt)
        {
            var result = new Dictionary<string, object>();
            result["invoice"] = receipt.InvoiceNo;
            result["total"] = receipt.Total;
            result["subtotal"] = receipt.Subtotal;
            result["discount"] = receipt.Discount;
            result["method"] = receipt.PaymentMethod;
            result["table"] = receipt.TableName;
            var lines = new List<object>();
            foreach (var line in receipt.Lines)
            {
                var row = new Dictionary<string, object>();
                row["name"] = line.Name;
                row["qty"] = line.Quantity;
                row["total"] = line.Total;
                lines.Add(row);
            }
            result["lines"] = lines;
            return result;
        }

        private static string Page()
        {
            if (_page != null) return _page;
            var asm = Assembly.GetExecutingAssembly();
            using (var stream = asm.GetManifestResourceStream("CafeCashier.Net.mobile.html"))
            {
                if (stream == null) return "<h1>mobile page missing</h1>";
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    _page = reader.ReadToEnd();
                }
            }
            return _page;
        }

        private static Dictionary<string, object> ReadBody(HttpListenerContext ctx)
        {
            if (!ctx.Request.HasEntityBody) return new Dictionary<string, object>();
            using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
            {
                var text = reader.ReadToEnd();
                if (string.IsNullOrWhiteSpace(text)) return new Dictionary<string, object>();
                var parsed = Json.ParseObject(text);
                return parsed ?? new Dictionary<string, object>();
            }
        }

        private static void WriteText(HttpListenerContext ctx, int status, string contentType, string body)
        {
            var bytes = Encoding.UTF8.GetBytes(body ?? "");
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = contentType;
            ctx.Response.ContentLength64 = bytes.Length;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
            ctx.Response.OutputStream.Close();
        }

        private static string Str(Dictionary<string, object> body, string key)
        {
            object value;
            if (body != null && body.TryGetValue(key, out value) && value != null) return Convert.ToString(value);
            return null;
        }

        private sealed class ApiError : Exception
        {
            public int Status { get; private set; }
            public ApiError(int status, string message) : base(message) { Status = status; }
        }

        private static decimal Dec(Dictionary<string, object> body, string key, decimal fallback)
        {
            object value;
            if (body != null && body.TryGetValue(key, out value) && value != null)
            {
                decimal parsed;
                if (decimal.TryParse(Convert.ToString(value), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsed)) return parsed;
            }
            return fallback;
        }
    }
}
