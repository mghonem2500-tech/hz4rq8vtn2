using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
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
        private static TcpListener _tcp;
        private static Thread _worker;
        private static volatile bool _running;
        private static string _page;
        private static string _verifiedAddress;

        public static bool Running { get { return _running; } }
        public static int Port { get; private set; }
        public static string LastError { get; private set; }
        public static string BaseUrl { get; private set; }

        /// <summary>
        /// True only once a real request has been answered. The panel reads this, not a flag that
        /// says somebody meant to start a server.
        /// </summary>
        public static bool Verified { get; private set; }

        /// <summary>
        /// Set when the server is running but something will stop a phone reaching it: no network
        /// at all, or a blocked port. Plain words, shown in the panel as it is.
        /// </summary>
        public static string LastWarning { get; private set; }

        /// <summary>The address that actually answered the request, which is the one to hand out.</summary>
        public static string VerifiedAddress { get { return _verifiedAddress; } }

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

        /// <summary>
        /// Every address this machine could be reached on, best first: an adapter with a gateway
        /// beats one without, a private range beats a public one, and a cable or Wi-Fi beats a
        /// virtual adapter nobody's phone can see.
        /// </summary>
        public static List<string> LanAddresses()
        {
            var strict = CollectAddresses(false);
            return strict.Count > 0 ? strict : CollectAddresses(true);
        }

        /// <summary>
        /// Real adapters first, because a VPN or a virtual switch is not what the shop's phones are
        /// on. If nothing is left, everything counts: a machine whose only card is a virtual one
        /// still has an address worth trying.
        /// </summary>
        private static List<string> CollectAddresses(bool includeVirtual)
        {
            var scored = new List<string>();
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var name = ((nic.Name ?? "") + " " + (nic.Description ?? "")).ToLowerInvariant();
                    if (!includeVirtual)
                    {
                        if (name.Contains("virtual") || name.Contains("vmware") || name.Contains("virtualbox")
                            || name.Contains("hyper-v") || name.Contains("vpn") || name.Contains("tap-")
                            || name.Contains("loopback") || name.Contains("bluetooth")) continue;
                    }

                    var props = nic.GetIPProperties();
                    var gateway = props.GatewayAddresses.Any(delegate (GatewayIPAddressInformation g)
                    {
                        return g.Address != null && !g.Address.Equals(IPAddress.Any);
                    });

                    foreach (var unicast in props.UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        var text = unicast.Address.ToString();
                        if (text.StartsWith("169.254.") || text.StartsWith("127.")) continue;
                        var score = 0;
                        if (gateway) score += 100;
                        if (IsPrivate(text)) score += 10;
                        if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) score += 6;
                        else if (nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet) score += 5;
                        scored.Add(score.ToString("000") + "|" + text);
                    }
                }
            }
            catch { }
            var result = new List<string>();
            foreach (var entry in scored.OrderByDescending(x => x))
            {
                var address = entry.Substring(entry.IndexOf('|') + 1);
                if (!result.Contains(address)) result.Add(address);
            }
            return result;
        }

        private static bool IsPrivate(string address)
        {
            return address.StartsWith("10.") || address.StartsWith("192.168.")
                || address.StartsWith("172.16.") || address.StartsWith("172.17.") || address.StartsWith("172.18.")
                || address.StartsWith("172.19.") || address.StartsWith("172.2") || address.StartsWith("172.30.")
                || address.StartsWith("172.31.");
        }

        public static string LanAddress()
        {
            var all = LanAddresses();
            return all.Count > 0 ? all[0] : "127.0.0.1";
        }

        public static string AddressText()
        {
            if (_running && !string.IsNullOrEmpty(_verifiedAddress)) return "http://" + _verifiedAddress + ":" + Port;
            var port = _running ? Port : SavedPort;
            return "http://" + LanAddress() + ":" + port;
        }

        public static bool Start(int port)
        {
            if (_running) return true;
            LastError = null;
            LastWarning = null;
            Verified = false;
            _verifiedAddress = null;
            BaseUrl = null;

            try
            {
                _tcp = new TcpListener(IPAddress.Any, port);
                _tcp.Start();
            }
            catch (SocketException ex)
            {
                LastError = Describe(ex, port);
                try { if (_tcp != null) _tcp.Stop(); } catch { }
                _tcp = null;
                _running = false;
                return false;
            }
            catch (Exception ex)
            {
                LastError = "تعذر تشغيل الخادم: " + ex.Message;
                try { if (_tcp != null) _tcp.Stop(); } catch { }
                _tcp = null;
                _running = false;
                return false;
            }

            Port = port;
            _running = true;
            _worker = new Thread(Loop);
            _worker.IsBackground = true;
            _worker.Name = "CafeCashierNet";
            _worker.Start();

            // A listener that is open is not a server that answers. Ask it, over HTTP, on the
            // address the phones will be given, and only then call it running.
            string answering;
            string why;
            if (!ProveAnswering(port, out answering, out why))
            {
                LastError = why;
                Stop();
                return false;
            }
            _verifiedAddress = answering;
            BaseUrl = "http://" + answering + ":" + port;
            LastWarning = why;
            Verified = true;
            return true;
        }

        /// <summary>
        /// The whole point of the panel: make a real request to a real address and require a real
        /// answer, then keep the address that answered.
        /// </summary>
        public static bool ProveAnswering(int port, out string address, out string why)
        {
            address = null;
            why = null;

            // The proof that the server is really up: a real HTTP request, to a real address, with
            // an answer coming back. A port that is merely open does not count.
            if (!Answers("127.0.0.1", port))
            {
                why = "الخادم فتح المنفذ لكنه مش بيرد على الجهاز نفسه. جرّب تقفله وتشغله تاني، ولو فضل كده غيّر المنفذ.";
                return false;
            }

            var candidates = LanAddresses();
            foreach (var candidate in candidates)
            {
                if (Answers(candidate, port))
                {
                    address = candidate;
                    return true;
                }
            }

            if (candidates.Count == 0)
            {
                address = "127.0.0.1";
                why = "الخادم شغال على الجهاز، بس الجهاز مش متصل بشبكة محلية، فالهاتف مش هيوصله. وصّل الجهاز بالراوتر (كيبل أو واي فاي) وبعدها اعمل إيقاف وتشغيل للخادم.";
                return true;
            }

            address = candidates[0];
            why = "الخادم شغال، بس عنوان الشبكة " + candidates[0] + " مش بيرد على نفسه. غالباً جدار حماية ويندوز مانع المنفذ " + port + " — نفّذ السطر المكتوب تحت مرة واحدة.";
            return true;
        }

        private static bool Answers(string host, int port)
        {
            try
            {
                var request = (HttpWebRequest)WebRequest.Create("http://" + host + ":" + port + "/api/ping");
                request.Timeout = 4000;
                request.Proxy = null;
                request.KeepAlive = false;
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    var text = reader.ReadToEnd();
                    return text.Contains("CafeCashier");
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Plain words for the ways a port can refuse to open.</summary>
        private static string Describe(SocketException ex, int port)
        {
            switch (ex.SocketErrorCode)
            {
                case SocketError.AddressAlreadyInUse:
                    return AnotherCopyRunning()
                        ? "البرنامج شغال في نسخة تانية على نفس الجهاز وماسكة المنفذ " + port + ". اقفل النسخة التانية أو غيّر المنفذ."
                        : "المنفذ " + port + " محجوز ببرنامج تاني على الجهاز. غيّر المنفذ (مثلاً " + (port + 1) + ") وجرّب تاني.";
                case SocketError.AccessDenied:
                    return "ويندوز رفض فتح المنفذ " + port + ". جرّب منفذ أعلى من 1024، أو شغّل البرنامج كمسؤول مرة واحدة.";
                case SocketError.AddressNotAvailable:
                    return "عنوان الشبكة غير متاح على الجهاز ده. تأكد إن الجهاز متصل بالشبكة.";
                default:
                    return "تعذر فتح المنفذ " + port + ": " + ex.Message;
            }
        }

        private static bool AnotherCopyRunning()
        {
            try
            {
                return Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName).Length > 1;
            }
            catch { return false; }
        }

        public static bool FirewallRuleExists(int port)
        {
            try
            {
                var psi = new ProcessStartInfo("netsh",
                    "advfirewall firewall show rule name=\"CafeCashier " + port + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var process = Process.Start(psi))
                {
                    if (process == null) return false;
                    process.StandardOutput.ReadToEnd();
                    process.WaitForExit(8000);
                    return process.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// Asks Windows, once, for the rule that lets the phones in. This is the one prompt the
        /// shop has to accept; everything else about the server is automatic.
        /// </summary>
        public static bool TryAddFirewallRule(int port)
        {
            if (FirewallRuleExists(port)) return true;
            try
            {
                var psi = new ProcessStartInfo("netsh",
                    "advfirewall firewall add rule name=\"CafeCashier " + port + "\" dir=in action=allow protocol=TCP localport=" + port + " profile=private,domain")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                var process = Process.Start(psi);
                if (process == null) return false;
                process.WaitForExit(60000);
                return FirewallRuleExists(port);
            }
            catch { return false; }
        }

        /// <summary>The one line he can run himself when the prompt was declined.</summary>
        public static string FirewallCommand(int port)
        {
            return "netsh advfirewall firewall add rule name=\"CafeCashier " + port + "\" dir=in action=allow protocol=TCP localport=" + port + " profile=private,domain";
        }

        public static void Stop()
        {
            _running = false;
            Verified = false;
            try { if (_tcp != null) _tcp.Stop(); } catch { }
            _tcp = null;
        }

        private static void Loop()
        {
            while (_running)
            {
                TcpClient client;
                try { client = _tcp.AcceptTcpClient(); }
                catch { if (!_running) return; continue; }
                ThreadPool.QueueUserWorkItem(delegate { Serve(client); });
            }
        }

        /// <summary>
        /// One connection, one request, one answer. The program speaks HTTP itself over a plain
        /// socket because HttpListener refuses to open a port for an account that is not an
        /// administrator, and that refusal is exactly what left the shop with a server that never
        /// started.
        /// </summary>
        private static void Serve(TcpClient client)
        {
            try
            {
                using (client)
                {
                    client.ReceiveTimeout = 15000;
                    client.SendTimeout = 15000;
                    var stream = client.GetStream();
                    var ctx = ReadRequest(stream);
                    if (ctx == null) return;
                    Handle(ctx);
                    WriteResponse(stream, ctx);
                }
            }
            catch { }
        }

        private static WebRequestContext ReadRequest(NetworkStream stream)
        {
            var buffer = new MemoryStream();
            var chunk = new byte[4096];
            var headerEnd = -1;
            while (headerEnd < 0)
            {
                var read = stream.Read(chunk, 0, chunk.Length);
                if (read <= 0) return null;
                buffer.Write(chunk, 0, read);
                if (buffer.Length > 65536) return null;
                headerEnd = FindHeaderEnd(buffer.ToArray());
            }

            var all = buffer.ToArray();
            var headerText = Encoding.ASCII.GetString(all, 0, headerEnd);
            var lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0) return null;
            var first = lines[0].Split(' ');
            if (first.Length < 2) return null;

            var ctx = new WebRequestContext();
            ctx.Method = first[0].ToUpperInvariant();
            var target = first[1];
            var question = target.IndexOf('?');
            ctx.Path = question >= 0 ? target.Substring(0, question) : target;
            ctx.Query = ParseQuery(question >= 0 ? target.Substring(question + 1) : "");

            for (var i = 1; i < lines.Length; i++)
            {
                var colon = lines[i].IndexOf(':');
                if (colon <= 0) continue;
                ctx.Headers[lines[i].Substring(0, colon).Trim().ToLowerInvariant()] = lines[i].Substring(colon + 1).Trim();
            }

            var length = 0;
            var lengthText = ctx.Header("content-length");
            if (!string.IsNullOrEmpty(lengthText)) int.TryParse(lengthText, out length);
            if (length < 0 || length > 4 * 1024 * 1024) length = 0;

            var body = new byte[length];
            var already = all.Length - (headerEnd + 4);
            var copied = Math.Min(already, length);
            if (copied > 0) Array.Copy(all, headerEnd + 4, body, 0, copied);
            var offset = copied;
            while (offset < length)
            {
                var read = stream.Read(body, offset, length - offset);
                if (read <= 0) break;
                offset += read;
            }
            ctx.BodyBytes = body;
            return ctx;
        }

        private static int FindHeaderEnd(byte[] data)
        {
            for (var i = 0; i + 3 < data.Length; i++)
            {
                if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10) return i;
            }
            return -1;
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(query)) return result;
            foreach (var pair in query.Split('&'))
            {
                if (pair.Length == 0) continue;
                var split = pair.IndexOf('=');
                var name = split >= 0 ? pair.Substring(0, split) : pair;
                var value = split >= 0 ? pair.Substring(split + 1) : "";
                try { result[Uri.UnescapeDataString(name.Replace("+", " "))] = Uri.UnescapeDataString(value.Replace("+", " ")); }
                catch { }
            }
            return result;
        }

        private static void WriteResponse(NetworkStream stream, WebRequestContext ctx)
        {
            var body = ctx.Body ?? new byte[0];
            var head = new StringBuilder();
            head.Append("HTTP/1.1 ").Append(ctx.StatusCode).Append(' ').Append(StatusText(ctx.StatusCode)).Append("\r\n");
            if (ctx.StatusCode != 204)
            {
                head.Append("Content-Type: ").Append(string.IsNullOrEmpty(ctx.ContentType) ? "text/plain; charset=utf-8" : ctx.ContentType).Append("\r\n");
                head.Append("Content-Length: ").Append(body.Length).Append("\r\n");
                head.Append("Cache-Control: no-store\r\n");
            }
            head.Append("Connection: close\r\n\r\n");
            var headBytes = Encoding.ASCII.GetBytes(head.ToString());
            stream.Write(headBytes, 0, headBytes.Length);
            if (ctx.StatusCode != 204 && body.Length > 0) stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        private static string StatusText(int status)
        {
            switch (status)
            {
                case 200: return "OK";
                case 204: return "No Content";
                case 400: return "Bad Request";
                case 401: return "Unauthorized";
                case 403: return "Forbidden";
                case 404: return "Not Found";
                case 500: return "Internal Server Error";
                default: return "OK";
            }
        }

        private static void Handle(WebRequestContext ctx)
        {
            var response = new Dictionary<string, object>();
            var status = 200;
            try
            {
                var path = string.IsNullOrEmpty(ctx.Path) ? "/" : ctx.Path.ToLowerInvariant();

                if (path == "/" || path == "/index.html")
                {
                    WriteText(ctx, 200, "text/html; charset=utf-8", Page());
                    return;
                }
                // The same phone page inside a frame of a chosen size. A desktop browser will not
                // lay a window out narrower than 500px, so a true phone-width picture (and a fixed
                // panel on a kiosk screen) needs the page framed at that width.
                if (path == "/frame")
                {
                    var frameWidth = 0;
                    var frameHeight = 0;
                    int.TryParse(ctx.QueryValue("w"), out frameWidth);
                    int.TryParse(ctx.QueryValue("h"), out frameHeight);
                    if (frameWidth < 200 || frameWidth > 2000) frameWidth = 390;
                    if (frameHeight < 200 || frameHeight > 2000) frameHeight = 844;
                    var inner = ctx.QueryValue("u");
                    if (string.IsNullOrEmpty(inner) || inner[0] != '/' || inner.StartsWith("//")) inner = "/";
                    var frame = "<!doctype html><html lang=\"ar\" dir=\"rtl\"><head><meta charset=\"utf-8\">" +
                        "<title>frame</title><style>html,body{margin:0;padding:0;background:#2a2a2e;overflow:hidden;" +
                        "display:flex;align-items:center;justify-content:center;height:100vh}" +
                        "iframe{display:block;width:" + frameWidth + "px;height:" + frameHeight + "px;border:0}</style></head>" +
                        "<body><iframe id=\"till\" src=\"" + inner.Replace("&", "&amp;").Replace("\"", "&quot;") + "\"></iframe>" +
                        "<script>setTimeout(function(){try{var w=document.getElementById('till').contentWindow;" +
                        "document.title='frame host='+window.innerWidth+' w='+w.innerWidth+' doc='+w.document.documentElement.scrollWidth;}catch(e){document.title='frame blocked';}},1500);</script>" +
                        "</body></html>";
                    WriteText(ctx, 200, "text/html; charset=utf-8", frame);
                    return;
                }

                if (path == "/favicon.ico")
                {
                    ctx.StatusCode = 204;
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
                    var device = ctx.Header("X-Device");
                    if (string.IsNullOrEmpty(device)) device = ctx.QueryValue("d");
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
            catch { }
        }

        private static int Dispatch(string path, Dictionary<string, object> body, Dictionary<string, object> response, User user)
        {
            // Who this device is signed in as, and what it is allowed to do. Every paired device may
            // ask, so the page can hide what the account cannot do instead of failing at the button.
            if (path == "/api/me")
            {
                var me = new Dictionary<string, object>();
                me["name"] = user != null ? user.Name : "";
                me["username"] = user != null ? user.Username : "";
                me["role"] = user != null ? user.Role : "";
                me["canSettle"] = UserRepo.Can(user, Permissions.Tables);
                me["canDiscount"] = CanDiscount(user);
                response["ok"] = true;
                response["data"] = me;
                return 200;
            }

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

                case "/api/kitchen/send":
                    return Mutate(body, delegate
                    {
                        response["printed"] = KitchenPrint.SendTable(Str(body, "table"));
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

                case "/api/pos/settle":
                    return SettleCounter(body, response, user);

                case "/api/customer":
                    return CustomerLookup(body, response);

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

        /// <summary>
        /// A customer by phone number, for the till's loyalty box: the name and the points balance,
        /// or a plain "nobody with that number" so the page can say so before the bill is paid.
        /// </summary>
        private static int CustomerLookup(Dictionary<string, object> body, Dictionary<string, object> response)
        {
            var phone = (Str(body, "phone") ?? "").Trim();
            var found = phone.Length == 0 ? null : CustomerRepo.ByPhone(phone);
            var row = new Dictionary<string, object>();
            row["found"] = found != null;
            if (found != null)
            {
                row["name"] = found.Name;
                row["points"] = found.Points;
                row["pointsText"] = CustomerRepo.PointsWord(found.Points);
            }
            response["ok"] = true;
            response["data"] = row;
            return 200;
        }

        /// <summary>
        /// A sale over the counter with no table behind it, the same path the till uses. The screen
        /// sends the items it has and the total it showed; the price is read here, and a total that
        /// does not match the shelf prices is refused rather than charged.
        /// </summary>
        private static int SettleCounter(Dictionary<string, object> body, Dictionary<string, object> response, User user)
        {
            var method = Str(body, "method");
            if (string.IsNullOrEmpty(method)) method = "cash";
            var splitRequested = Arr(body, "parts");
            if (splitRequested.Count == 0 && method != "cash") throw new ApiError(400, "طريقة الدفع غير معروفة.");
            var discount = Dec(body, "discount", 0m);
            var expected = Dec(body, "expectTotal", -1m);

            ReceiptModel receipt = null;
            var status = Mutate(body, delegate
            {
                var shift = RequireShift();
                var requested = Arr(body, "lines");
                if (requested.Count == 0) throw new ApiError(400, "لا يوجد أصناف في الفاتورة.");

                var items = ItemRepo.All(true);
                var lines = new List<OrderLine>();
                foreach (var entry in requested)
                {
                    var row = entry as Dictionary<string, object>;
                    if (row == null) continue;
                    var id = Str(row, "item");
                    var item = items.Find(delegate (MenuItem m) { return m.Id == id; });
                    if (item == null) throw new ApiError(400, "الصنف غير موجود: " + id);
                    var qty = Dec(row, "qty", 0m);
                    if (qty <= 0m) throw new ApiError(400, "الكمية لازم تكون أكبر من صفر.");
                    lines.Add(new OrderLine
                    {
                        ItemId = item.Id,
                        ItemName = item.Name,
                        Price = item.Price,
                        Quantity = qty,
                        Notes = Str(row, "notes") ?? "",
                        CreatedAt = DateTime.Now
                    });
                }

                var subtotal = lines.Sum(l => l.LineTotal);
                if (expected < 0m) throw new ApiError(400, "لم تُرسل قيمة الفاتورة المتوقعة من الشاشة.");
                if (Math.Abs(expected - subtotal) > 0.005m)
                    throw new ApiError(409, "الأسعار اتغيرت على الكمبيوتر. حدّث الشاشة ثم أعد المحاولة.");
                if (discount < 0m) throw new ApiError(400, "الخصم لا يكون بالسالب.");
                var maxPercent = SettingsRepo.GetDecimal("max_discount_percent", 20m);
                var maxAllowed = Math.Round(subtotal * maxPercent / 100m, 2);
                if (discount > maxAllowed)
                    throw new ApiError(400, "الخصم أكبر من المسموح (" + maxPercent.ToString("0.##") + "% = " + Money.Format(maxAllowed) + ").");
                if (discount > 0m && !CanDiscount(user)) throw new ApiError(403, "لا تملك صلاحية الخصم على الفاتورة.");

                var cashier = user != null && !string.IsNullOrEmpty(user.Name) ? user.Name : shift.CashierName;
                if (splitRequested.Count > 0)
                {
                    // كاش + تحويل على نفس الفاتورة، مثل ما الشاشة الكبيرة بتعمل
                    var parts = new List<SalePart>();
                    foreach (var entry in splitRequested)
                    {
                        var row = entry as Dictionary<string, object>;
                        if (row == null) continue;
                        var partMethod = Str(row, "method");
                        if (string.IsNullOrEmpty(partMethod)) partMethod = "cash";
                        parts.Add(new SalePart(partMethod, Dec(row, "amount", 0m)));
                    }
                    receipt = SaleRepo.SettleCounterSplit(lines, parts, discount, shift, cashier, "");
                }
                else
                {
                    receipt = SaleRepo.SettleCounter(lines, method, discount, shift, cashier, "");
                }

                // loyalty: the phone number the page sent earns the same points the desk would give
                var customerPhone = (Str(body, "customer") ?? "").Trim();
                if (customerPhone.Length > 0 && receipt != null)
                {
                    var customer = CustomerRepo.ByPhone(customerPhone);
                    if (customer != null)
                    {
                        var earned = CustomerRepo.Earn(customer.Id, receipt.Total, receipt.InvoiceNo, "");
                        if (earned > 0m) response["points"] = earned;
                    }
                }
            }, response);

            if (receipt != null) response["receipt"] = ReceiptJson(receipt);
            return status;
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
                case "/api/pos/settle":
                case "/api/customer":
                    return Permissions.Tables;
                case "/api/kitchen":
                case "/api/kitchen/state":
                case "/api/kitchen/send":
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
            result["loyalty"] = CustomerRepo.Enabled;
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
                // when the table was opened, so the phone can show the same session clock the
                // desktop tile shows, instead of a blank where the time goes
                var openLines = OrderRepo.ForTable(st.Table.Id);
                if (openLines.Count > 0)
                {
                    var first = openLines[0].CreatedAt;
                    foreach (var openLine in openLines) if (openLine.CreatedAt < first) first = openLine.CreatedAt;
                    row["since"] = first.ToString("yyyy-MM-dd HH:mm:ss");
                }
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

        private static Dictionary<string, object> ReadBody(WebRequestContext ctx)
        {
            if (!ctx.HasEntityBody) return new Dictionary<string, object>();
            using (var reader = new StreamReader(ctx.InputStream, Encoding.UTF8))
            {
                var text = reader.ReadToEnd();
                if (string.IsNullOrWhiteSpace(text)) return new Dictionary<string, object>();
                var parsed = Json.ParseObject(text);
                return parsed ?? new Dictionary<string, object>();
            }
        }

        private static void WriteText(WebRequestContext ctx, int status, string contentType, string body)
        {
            ctx.StatusCode = status;
            ctx.ContentType = contentType;
            ctx.Body = Encoding.UTF8.GetBytes(body ?? "");
        }

        /// <summary>
        /// One request and its answer, in the shapes the handlers already spoke, so the routing,
        /// the permissions and the JSON did not have to change when the socket underneath did.
        /// </summary>
        internal sealed class WebRequestContext
        {
            public string Method;
            public string Path;
            public Dictionary<string, string> Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public byte[] BodyBytes;
            public int StatusCode = 200;
            public string ContentType;
            public byte[] Body;

            public bool HasEntityBody { get { return BodyBytes != null && BodyBytes.Length > 0; } }
            public Stream InputStream { get { return new MemoryStream(BodyBytes ?? new byte[0]); } }
            public string Header(string name)
            {
                string value;
                return Headers.TryGetValue(name ?? "", out value) ? value : null;
            }
            public string QueryValue(string name)
            {
                string value;
                return Query.TryGetValue(name ?? "", out value) ? value : null;
            }
        }

        private static List<object> Arr(Dictionary<string, object> body, string key)
        {
            object value;
            if (body != null && body.TryGetValue(key, out value))
            {
                var list = value as List<object>;
                if (list != null) return list;
            }
            return new List<object>();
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
