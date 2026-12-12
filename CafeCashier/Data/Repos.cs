using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.Linq;
using CafeCashier.Services;

namespace CafeCashier.Data
{
    public static class SettingsRepo
    {
        private static Dictionary<string, string> _cache;
        private static readonly object _lock = new object();

        public static void Invalidate()
        {
            lock (_lock) { _cache = null; }
        }

        private static Dictionary<string, string> All()
        {
            lock (_lock)
            {
                if (_cache != null) return _cache;
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in Db.Query("SELECT key, value FROM settings", r =>
                    new KeyValuePair<string, string>(Db.S(r, "key"), Db.S(r, "value"))))
                {
                    if (row.Key != null) map[row.Key] = row.Value;
                }
                _cache = map;
                return map;
            }
        }

        public static string Get(string key, string fallback)
        {
            string v;
            if (All().TryGetValue(key, out v) && v != null) return v;
            return fallback;
        }

        public static void Set(string key, string value)
        {
            Db.Exec("INSERT INTO settings(key, value) VALUES(@p0, @p1) " +
                    "ON CONFLICT(key) DO UPDATE SET value = @p1", key, value);
            Invalidate();
        }

        public static decimal GetDecimal(string key, decimal fallback)
        {
            var raw = Get(key, null);
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            decimal v;
            if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out v)) return v;
            return fallback;
        }

        public static int GetInt(string key, int fallback)
        {
            var raw = Get(key, null);
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            int v;
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            return fallback;
        }

        public static string CafeName { get { return Get("cafe_name", "كافيه العميد"); } }
        public static string PrinterName { get { return Get("printer_name", ""); } }
        public static string Footer { get { return Get("receipt_footer", "شكراً لزيارتكم"); } }
    }

    public static class TableRepo
    {
        private static CafeTable Map(SQLiteDataReader r)
        {
            return new CafeTable
            {
                Id = Db.S(r, "id"),
                Name = Db.S(r, "name"),
                Type = Db.S(r, "type"),
                Section = Db.S(r, "section"),
                Capacity = Db.I(r, "capacity"),
                CustomerName = Db.S(r, "customer_name"),
                SortOrder = Db.I(r, "sort_order"),
                IsActive = Db.I(r, "is_active") != 0
            };
        }

        public static List<CafeTable> All()
        {
            return Db.Query("SELECT * FROM cafe_tables WHERE is_active = 1 ORDER BY sort_order, name", Map);
        }

        public static CafeTable Get(string id)
        {
            return Db.QuerySingle("SELECT * FROM cafe_tables WHERE id = @p0", Map, id);
        }

        /// <summary>Every table, including the ones taken off the floor, for the management screen.</summary>
        public static List<CafeTable> AllWithInactive()
        {
            return Db.Query("SELECT * FROM cafe_tables ORDER BY sort_order, name", Map);
        }

        public static List<string> Sections()
        {
            return Db.Query("SELECT name FROM sections ORDER BY sort_order, name", r => r.GetString(0));
        }

        public static void AddSection(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) throw new InvalidOperationException("اكتب اسم القسم");
            if (Sections().Exists(x => string.Equals(x, name, StringComparison.Ordinal)))
                throw new InvalidOperationException("يوجد قسم بنفس الاسم");
            var order = Db.ScalarInt("SELECT COALESCE(MAX(sort_order), 0) + 1 FROM sections");
            Db.Exec("INSERT INTO sections(id, name, sort_order) VALUES(@p0, @p1, @p2)",
                "sec_" + Guid.NewGuid().ToString("N").Substring(0, 10), name, order);
        }

        /// <summary>Renames a section and carries every table in it along.</summary>
        public static void RenameSection(string from, string to)
        {
            to = (to ?? "").Trim();
            if (to.Length == 0) throw new InvalidOperationException("اكتب اسم القسم");
            if (string.Equals(from, to, StringComparison.Ordinal)) return;
            if (Sections().Exists(x => string.Equals(x, to, StringComparison.Ordinal)))
                throw new InvalidOperationException("يوجد قسم بنفس الاسم");
            Db.Tx(conn =>
            {
                using (var cmd = Db.Cmd(conn, "UPDATE sections SET name = @p0 WHERE name = @p1", to, from))
                    cmd.ExecuteNonQuery();
                using (var cmd = Db.Cmd(conn, "UPDATE cafe_tables SET section = @p0, updated_at = @p1 WHERE section = @p2", to, DateTime.Now, from))
                    cmd.ExecuteNonQuery();
            });
        }

        /// <summary>
        /// A section goes only when no table points at it, stopped ones included: a stopped table
        /// left behind in a deleted section would have nowhere to come back to.
        /// </summary>
        public static void DeleteSection(string name)
        {
            var active = Db.ScalarInt("SELECT COUNT(*) FROM cafe_tables WHERE section = @p0 AND is_active = 1", name);
            var stopped = Db.ScalarInt("SELECT COUNT(*) FROM cafe_tables WHERE section = @p0 AND is_active = 0", name);
            if (active > 0 || stopped > 0)
            {
                var detail = stopped > 0
                    ? active + " شغالة و" + stopped + " موقوفة"
                    : ArabicWords.Tables(active);
                throw new InvalidOperationException("القسم فيه " + detail + ". انقلها لقسم آخر من زرار تعديل الترابيزة الأول.");
            }
            Db.Exec("DELETE FROM sections WHERE name = @p0", name);
        }

        public static string AddTable(string name, string section, int capacity, string type)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) throw new InvalidOperationException("اكتب اسم الترابيزة");
            if (Db.ScalarInt("SELECT COUNT(*) FROM cafe_tables WHERE name = @p0 AND is_active = 1", name) > 0)
                throw new InvalidOperationException("يوجد ترابيزة بنفس الاسم");
            if (capacity < 1) capacity = 1;
            var order = Db.ScalarInt("SELECT COALESCE(MAX(sort_order), 0) + 1 FROM cafe_tables");
            var id = "t_" + Guid.NewGuid().ToString("N").Substring(0, 10);
            Db.Exec(@"INSERT INTO cafe_tables(id, name, type, section, capacity, customer_name, sort_order, is_active, created_at, updated_at)
                      VALUES(@p0, @p1, @p2, @p3, @p4, '', @p5, 1, @p6, @p6)",
                id, name, string.IsNullOrEmpty(type) ? "regular" : type, section ?? "", capacity, order, DateTime.Now);
            return id;
        }

        public static void UpdateTable(string id, string name, string section, int capacity, int sortOrder)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) throw new InvalidOperationException("اكتب اسم الترابيزة");
            if (capacity < 1) capacity = 1;
            Db.Exec("UPDATE cafe_tables SET name = @p0, section = @p1, capacity = @p2, sort_order = @p3, updated_at = @p4 WHERE id = @p5",
                name, section ?? "", capacity, sortOrder, DateTime.Now, id);
        }

        /// <summary>
        /// Takes a table off the floor without touching a single sale: the history stays, the table
        /// just stops appearing where a cashier picks one.
        /// </summary>
        public static void DeactivateTable(string id)
        {
            var open = Db.ScalarInt("SELECT COUNT(*) FROM order_lines WHERE table_id = @p0", id);
            if (open > 0) throw new InvalidOperationException("على الترابيزة طلب مفتوح. حصّله أو ألغيه أولاً.");
            var rentals = Db.ScalarInt("SELECT COUNT(*) FROM rentals WHERE table_id = @p0 AND status = 'active'", id);
            if (rentals > 0) throw new InvalidOperationException("على الترابيزة وقت شغال. أوقفه أولاً.");
            Db.Exec("UPDATE cafe_tables SET is_active = 0, updated_at = @p0 WHERE id = @p1", DateTime.Now, id);
        }

        public static void ActivateTable(string id)
        {
            Db.Exec("UPDATE cafe_tables SET is_active = 1, updated_at = @p0 WHERE id = @p1", DateTime.Now, id);
        }

        public static void SetCustomer(string tableId, string customerName)
        {
            Db.Exec("UPDATE cafe_tables SET customer_name = @p0, updated_at = @p1 WHERE id = @p2",
                customerName ?? "", DateTime.Now, tableId);
        }

        public static List<TableStatus> Statuses()
        {
            var tables = All();
            var orderTotals = new Dictionary<string, Tuple<decimal, int>>();
            foreach (var row in Db.Query(
                "SELECT table_id, SUM(price * quantity) AS total, COUNT(*) AS cnt FROM order_lines GROUP BY table_id",
                r => new { Id = Db.S(r, "table_id"), Total = Db.D(r, "total"), Count = Db.I(r, "cnt") }))
            {
                orderTotals[row.Id] = Tuple.Create(row.Total, row.Count);
            }

            var rentals = new Dictionary<string, Rental>();
            foreach (var rental in Db.Query("SELECT * FROM rentals WHERE status = 'active'", RentalRepo.Map))
            {
                rentals[rental.TableId] = rental;
            }

            var result = new List<TableStatus>();
            foreach (var t in tables)
            {
                var status = new TableStatus { Table = t, CustomerName = t.CustomerName ?? "" };
                Tuple<decimal, int> agg;
                if (orderTotals.TryGetValue(t.Id, out agg))
                {
                    status.OrdersTotal = agg.Item1;
                    status.OrderCount = agg.Item2;
                }
                Rental active;
                if (rentals.TryGetValue(t.Id, out active)) status.ActiveRental = active;
                result.Add(status);
            }
            return result;
        }

        /// <summary>Moves the whole open session (orders, rental timer, customer) to another table.</summary>
        public static void MoveSession(string fromId, string toId)
        {
            var source = Get(fromId);
            var target = Get(toId);
            if (source == null || target == null) throw new InvalidOperationException("ترابيزة غير موجودة");

            Db.Tx(conn =>
            {
                using (var cmd = Db.Cmd(conn, "UPDATE order_lines SET table_id = @p0 WHERE table_id = @p1", toId, fromId))
                    cmd.ExecuteNonQuery();
                using (var cmd = Db.Cmd(conn, "UPDATE rentals SET table_id = @p0 WHERE table_id = @p1 AND status = 'active'", toId, fromId))
                    cmd.ExecuteNonQuery();
                using (var cmd = Db.Cmd(conn, "UPDATE cafe_tables SET customer_name = @p0, updated_at = @p1 WHERE id = @p2",
                    source.CustomerName ?? "", DateTime.Now, toId))
                    cmd.ExecuteNonQuery();
                using (var cmd = Db.Cmd(conn, "UPDATE cafe_tables SET customer_name = '', updated_at = @p0 WHERE id = @p1", DateTime.Now, fromId))
                    cmd.ExecuteNonQuery();
            });
        }

        /// <summary>Merges another table's session into this one, joining the customer names.</summary>
        public static void MergeSession(string fromId, string toId)
        {
            var source = Get(fromId);
            var target = Get(toId);
            if (source == null || target == null) throw new InvalidOperationException("ترابيزة غير موجودة");

            var name = (target.CustomerName ?? "").Trim();
            var other = (source.CustomerName ?? "").Trim();
            if (name.Length == 0) name = other;
            else if (other.Length > 0 && !string.Equals(name, other, StringComparison.Ordinal)) name = name + " + " + other;

            Db.Tx(conn =>
            {
                using (var cmd = Db.Cmd(conn, "UPDATE order_lines SET table_id = @p0 WHERE table_id = @p1", toId, fromId))
                    cmd.ExecuteNonQuery();
                using (var cmd = Db.Cmd(conn, "UPDATE rentals SET table_id = @p0 WHERE table_id = @p1 AND status = 'active'", toId, fromId))
                    cmd.ExecuteNonQuery();
                using (var cmd = Db.Cmd(conn, "UPDATE cafe_tables SET customer_name = @p0, updated_at = @p1 WHERE id = @p2", name, DateTime.Now, toId))
                    cmd.ExecuteNonQuery();
                using (var cmd = Db.Cmd(conn, "UPDATE cafe_tables SET customer_name = '', updated_at = @p0 WHERE id = @p1", DateTime.Now, fromId))
                    cmd.ExecuteNonQuery();
            });
        }
    }

    public static class ItemRepo
    {
        private static MenuItem Map(SQLiteDataReader r)
        {
            return new MenuItem
            {
                Id = Db.S(r, "id"),
                Name = Db.S(r, "name"),
                Price = Db.D(r, "price"),
                Category = Db.S(r, "category"),
                SortOrder = Db.I(r, "sort_order"),
                IsActive = Db.B(r, "is_active"),
                Cost = Db.D(r, "cost"),
                Quick = Db.B(r, "quick")
            };
        }

        public static List<MenuItem> All(bool onlyActive)
        {
            var sql = onlyActive
                ? "SELECT * FROM items WHERE is_active = 1 ORDER BY category, sort_order, name"
                : "SELECT * FROM items ORDER BY category, sort_order, name";
            return Db.Query(sql, Map);
        }

        public static List<string> Categories()
        {
            var list = Db.Query("SELECT DISTINCT category FROM items WHERE is_active = 1 AND category <> '' ORDER BY category",
                r => Db.S(r, "category"));
            return list.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        }

        /// <summary>
        /// Saves the product and writes its line in the products log in the same transaction, so the
        /// log can never claim a change that did not happen.
        /// </summary>
        public static void Save(MenuItem item)
        {
            if (string.IsNullOrWhiteSpace(item.Id)) item.Id = "itm_" + Guid.NewGuid().ToString("N").Substring(0, 10);
            Db.Tx(conn =>
            {
                using (var cmd = Db.Cmd(conn, @"INSERT INTO items(id, name, price, category, sort_order, is_active, cost, quick, created_at, updated_at)
                      VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p8)
                      ON CONFLICT(id) DO UPDATE SET name = @p1, price = @p2, category = @p3,
                        sort_order = @p4, is_active = @p5, cost = @p6, quick = @p7, updated_at = @p8",
                    item.Id, item.Name, item.Price, item.Category ?? "", item.SortOrder,
                    item.IsActive ? 1 : 0, item.Cost, item.Quick ? 1 : 0, DateTime.Now))
                    cmd.ExecuteNonQuery();

                AuditRepo.Write(conn, Session.Name, "items", item.IsActive ? "save" : "deactivate",
                    item.Name + " — السعر " + Money.Format(item.Price) + " والتكلفة " + Money.Format(item.Cost) +
                    (item.Quick ? " — صنف سريع" : "") + (item.IsActive ? "" : " — غير متاح للبيع"));
            });
        }

        public static void Delete(string id)
        {
            Db.Exec("DELETE FROM items WHERE id = @p0", id);
        }
    }

    public class KitchenLine
    {
        public string Id { get; set; }
        public string TableId { get; set; }
        public string TableName { get; set; }
        public string ItemName { get; set; }
        public decimal Quantity { get; set; }
        public string Notes { get; set; }
        public string State { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? StateAt { get; set; }

        public int AgeMinutes
        {
            get { return (int)Math.Max(0, (DateTime.Now - CreatedAt).TotalMinutes); }
        }

        public string StateLabel
        {
            get
            {
                if (State == "preparing") return "تحت التحضير";
                if (State == "ready") return "جاهز";
                if (State == "served") return "تم التسليم";
                return "جديد";
            }
        }
    }

    public class KitchenTicket
    {
        public string TableId { get; set; }
        public string TableName { get; set; }
        public List<KitchenLine> Lines { get; set; }
        public string State { get; set; }
        public DateTime OpenedAt { get; set; }

        public int AgeMinutes
        {
            get { return (int)Math.Max(0, (DateTime.Now - OpenedAt).TotalMinutes); }
        }

        public string StateLabel
        {
            get
            {
                if (State == "preparing") return "تحت التحضير";
                if (State == "ready") return "جاهز";
                if (State == "served") return "تم التسليم";
                return "جديد";
            }
        }

        public KitchenTicket()
        {
            Lines = new List<KitchenLine>();
            State = "new";
        }
    }

    /// <summary>
    /// The kitchen's view of the open order lines: what is waiting, what is being made and what is
    /// ready to carry out. Marking a line never touches money or stock; it only moves the line along.
    /// </summary>
    public static class KitchenRepo
    {
        public static readonly string[] States = new[] { "new", "preparing", "ready", "served" };

        private static KitchenLine Map(SQLiteDataReader r)
        {
            return new KitchenLine
            {
                Id = Db.S(r, "id"),
                TableId = Db.S(r, "table_id"),
                TableName = Db.S(r, "table_name"),
                ItemName = Db.S(r, "item_name"),
                Quantity = Db.D(r, "quantity"),
                Notes = Db.S(r, "notes"),
                State = Db.S(r, "state"),
                CreatedAt = Db.Dt(r, "created_at"),
                StateAt = string.IsNullOrEmpty(Db.S(r, "state_at")) ? (DateTime?)null : Db.Dt(r, "state_at")
            };
        }

        /// <summary>Everything not yet handed over, oldest first, with the table it belongs to.</summary>
        public static List<KitchenLine> Open()
        {
            return Db.Query(@"SELECT l.*, COALESCE(t.name, '') AS table_name
                              FROM order_lines l LEFT JOIN cafe_tables t ON t.id = l.table_id
                              WHERE COALESCE(l.state, 'new') <> 'served'
                              ORDER BY l.created_at", Map);
        }

        public static int NewCount()
        {
            return Db.ScalarInt("SELECT COUNT(*) FROM order_lines WHERE COALESCE(state, 'new') = 'new'");
        }

        /// <summary>
        /// One ticket per table: everything still open on that table, oldest first. The kitchen works
        /// per ticket, not per line, so one tap moves the whole order on.
        /// </summary>
        public static List<KitchenTicket> Tickets()
        {
            var lines = Open();
            var order = new List<string>();
            var grouped = new Dictionary<string, List<KitchenLine>>();
            foreach (var line in lines)
            {
                var key = string.IsNullOrEmpty(line.TableId) ? "?" : line.TableId;
                List<KitchenLine> bucket;
                if (!grouped.TryGetValue(key, out bucket))
                {
                    bucket = new List<KitchenLine>();
                    grouped[key] = bucket;
                    order.Add(key);
                }
                bucket.Add(line);
            }

            var tickets = new List<KitchenTicket>();
            foreach (var key in order)
            {
                var bucket = grouped[key];
                var ticket = new KitchenTicket
                {
                    TableId = key,
                    TableName = string.IsNullOrEmpty(bucket[0].TableName) ? "بدون ترابيزة" : bucket[0].TableName,
                    Lines = bucket,
                    OpenedAt = bucket[0].CreatedAt
                };
                // The ticket is only as far along as its slowest line.
                var rank = 3;
                foreach (var line in bucket)
                {
                    var r = Array.IndexOf(States, string.IsNullOrEmpty(line.State) ? "new" : line.State);
                    if (r >= 0 && r < rank) rank = r;
                }
                ticket.State = States[rank];
                tickets.Add(ticket);
            }

            // Newest ticket on top: a fresh order lands where the cook is already looking.
            tickets.Sort(delegate (KitchenTicket a, KitchenTicket b) { return b.OpenedAt.CompareTo(a.OpenedAt); });
            return tickets;
        }

        /// <summary>Moves every line of a ticket to the next state in one go.</summary>
        public static void AdvanceTicket(string tableId, string toState)
        {
            if (string.IsNullOrEmpty(tableId)) throw new InvalidOperationException("اختر طلباً أولاً");
            if (Array.IndexOf(States, toState) < 0) throw new InvalidOperationException("حالة غير معروفة: " + toState);
            Db.Exec("UPDATE order_lines SET state = @p0, state_at = @p1 WHERE table_id = @p2 AND COALESCE(state, 'new') <> 'served'",
                toState, DateTime.Now, tableId);
        }

        public static void SetState(string lineId, string state)
        {
            if (string.IsNullOrEmpty(lineId)) throw new InvalidOperationException("اختر سطراً أولاً");
            if (Array.IndexOf(States, state) < 0) throw new InvalidOperationException("حالة غير معروفة: " + state);
            Db.Exec("UPDATE order_lines SET state = @p0, state_at = @p1 WHERE id = @p2", state, DateTime.Now, lineId);
        }

        /// <summary>The next state a line moves to when the kitchen taps it once.</summary>
        public static string Next(string state)
        {
            if (state == "new") return "preparing";
            if (state == "preparing") return "ready";
            if (state == "ready") return "served";
            return "served";
        }
    }

    public static class OrderRepo
    {
        private static OrderLine Map(SQLiteDataReader r)
        {
            return new OrderLine
            {
                Id = Db.S(r, "id"),
                TableId = Db.S(r, "table_id"),
                ItemId = Db.S(r, "item_id"),
                ItemName = Db.S(r, "item_name"),
                Price = Db.D(r, "price"),
                Quantity = Db.D(r, "quantity"),
                Notes = Db.S(r, "notes"),
                CreatedAt = Db.Dt(r, "created_at"),
                State = Db.S(r, "state"),
                StateAt = string.IsNullOrEmpty(Db.S(r, "state_at")) ? (DateTime?)null : Db.Dt(r, "state_at")
            };
        }

        public static List<OrderLine> ForTable(string tableId)
        {
            return Db.Query("SELECT * FROM order_lines WHERE table_id = @p0 ORDER BY created_at", Map, tableId);
        }

        public static void Add(string tableId, string itemId, string itemName, decimal price, decimal qty, string notes, string shiftId)
        {
            Db.Exec(@"INSERT INTO order_lines(id, table_id, item_id, item_name, price, quantity, notes, created_at, shift_id, business_date)
                      VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9)",
                "ord_" + Guid.NewGuid().ToString("N").Substring(0, 12), tableId, itemId, itemName, price, qty,
                notes ?? "", DateTime.Now, shiftId, BusinessDate.Key());
        }

        public static void SetQuantity(string lineId, decimal qty)
        {
            if (qty <= 0)
            {
                Db.Exec("DELETE FROM order_lines WHERE id = @p0", lineId);
                return;
            }
            Db.Exec("UPDATE order_lines SET quantity = @p0 WHERE id = @p1", qty, lineId);
        }

        public static void SetNotes(string lineId, string notes)
        {
            Db.Exec("UPDATE order_lines SET notes = @p0 WHERE id = @p1", notes ?? "", lineId);
        }

        public static void Remove(string lineId)
        {
            Db.Exec("DELETE FROM order_lines WHERE id = @p0", lineId);
        }

        public static decimal Total(string tableId)
        {
            return Db.ScalarDecimal("SELECT COALESCE(SUM(price * quantity), 0) FROM order_lines WHERE table_id = @p0", tableId);
        }

        public static void Clear(string tableId)
        {
            Db.Exec("DELETE FROM order_lines WHERE table_id = @p0", tableId);
        }

        /// <summary>How many lines a table holds right now.</summary>
        public static int Count(string tableId)
        {
            if (string.IsNullOrEmpty(tableId)) return 0;
            return Db.ScalarInt("SELECT COUNT(*) FROM order_lines WHERE table_id = @p0", tableId);
        }
    }

    public static class RentalRepo
    {
        internal static Rental Map(SQLiteDataReader r)
        {
            return new Rental
            {
                Id = Db.S(r, "id"),
                TableId = Db.S(r, "table_id"),
                RentalType = Db.S(r, "rental_type"),
                StartTime = Db.Dt(r, "start_time"),
                DurationSeconds = Db.I(r, "duration_seconds"),
                Price = Db.D(r, "price"),
                Rate30 = Db.D(r, "rate_30"),
                Rate60 = Db.D(r, "rate_60"),
                RateOpen = Db.D(r, "rate_open"),
                Status = Db.S(r, "status"),
                ShiftId = Db.S(r, "shift_id"),
                BusinessDate = Db.S(r, "business_date")
            };
        }

        /// <summary>The rentals that are past their booked time right now, latest start last.</summary>
        public static List<Rental> Overtime()
        {
            var rows = Db.Query("SELECT * FROM rentals WHERE status = 'active' ORDER BY start_time", Map);
            var late = new List<Rental>();
            var now = DateTime.Now;
            foreach (var rental in rows) if (RentalMath.Overtime(rental, now) > TimeSpan.Zero) late.Add(rental);
            return late;
        }

        public static Rental Active(string tableId)
        {
            return Db.QuerySingle("SELECT * FROM rentals WHERE table_id = @p0 AND status = 'active' ORDER BY start_time DESC LIMIT 1", Map, tableId);
        }

        public static decimal Rate30 { get { return SettingsRepo.GetDecimal("rental_price_30min", 15m); } }
        public static decimal Rate60 { get { return SettingsRepo.GetDecimal("rental_price_60min", 30m); } }
        public static decimal RateOpen { get { return SettingsRepo.GetDecimal("rental_price_open_half_hour", 15m); } }

        public static Rental Start(string tableId, string rentalType, string shiftId)
        {
            if (Active(tableId) != null) throw new InvalidOperationException("يوجد إيجار نشط على هذه الطاولة");

            decimal price = 0m;
            int duration = 0;
            switch ((rentalType ?? "").ToLowerInvariant())
            {
                case "30min": price = Rate30; duration = 30 * 60; break;
                case "60min": price = Rate60; duration = 60 * 60; break;
                case "open": price = 0m; duration = 0; break;
                default: throw new InvalidOperationException("نوع الإيجار غير معروف");
            }

            var rental = new Rental
            {
                Id = "rnt_" + Guid.NewGuid().ToString("N").Substring(0, 12),
                TableId = tableId,
                RentalType = rentalType.ToLowerInvariant(),
                StartTime = DateTime.Now,
                DurationSeconds = duration,
                Price = price,
                Rate30 = Rate30,
                Rate60 = Rate60,
                RateOpen = RateOpen,
                Status = "active",
                ShiftId = shiftId,
                BusinessDate = BusinessDate.Key()
            };

            Db.Exec(@"INSERT INTO rentals(id, table_id, rental_type, start_time, duration_seconds, price, rate_30, rate_60, rate_open, status, shift_id, business_date, closed_at)
                      VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, 'active', @p9, @p10, NULL)",
                rental.Id, rental.TableId, rental.RentalType, rental.StartTime, rental.DurationSeconds,
                rental.Price, rental.Rate30, rental.Rate60, rental.RateOpen, rental.ShiftId, rental.BusinessDate);
            return rental;
        }

        public static void AddTime(string tableId, string extraType)
        {
            var rental = Active(tableId);
            if (rental == null) throw new InvalidOperationException("لا يوجد إيجار نشط لهذه الطاولة");
            if (rental.IsOpenMode) throw new InvalidOperationException("الإيجار المفتوح لا يقبل إضافة وقت");

            int extraDuration = 0;
            decimal extraPrice = 0m;
            switch ((extraType ?? "").ToLowerInvariant())
            {
                case "30min": extraDuration = 30 * 60; extraPrice = rental.Rate30; break;
                case "60min": extraDuration = 60 * 60; extraPrice = rental.Rate60; break;
                default: throw new InvalidOperationException("نوع الوقت غير معروف");
            }

            Db.Exec("UPDATE rentals SET duration_seconds = duration_seconds + @p0, price = price + @p1 WHERE id = @p2",
                extraDuration, extraPrice, rental.Id);
        }

        public static void Cancel(string tableId)
        {
            var rental = Active(tableId);
            if (rental == null) return;
            Db.Exec("UPDATE rentals SET status = 'cancelled', closed_at = @p0 WHERE id = @p1", DateTime.Now, rental.Id);
        }

        internal static void Close(SQLiteConnection conn, string rentalId)
        {
            using (var cmd = Db.Cmd(conn, "UPDATE rentals SET status = 'closed', closed_at = @p0 WHERE id = @p1", DateTime.Now, rentalId))
                cmd.ExecuteNonQuery();
        }
    }

    public static class ShiftRepo
    {
        private static Shift Map(SQLiteDataReader r)
        {
            return new Shift
            {
                ShiftId = Db.S(r, "shift_id"),
                CashierName = Db.S(r, "cashier_name"),
                StartTime = Db.Dt(r, "start_time"),
                EndTime = Db.DtNull(r, "end_time"),
                StartCash = Db.D(r, "start_cash"),
                CountedCash = Db.DNull(r, "counted_cash"),
                ExpectedCash = Db.DNull(r, "expected_cash"),
                Status = Db.S(r, "status"),
                BusinessDate = Db.S(r, "business_date")
            };
        }

        public static Shift Active()
        {
            return Db.QuerySingle("SELECT * FROM shifts WHERE status = 'open' ORDER BY start_time DESC LIMIT 1", Map);
        }

        public static Shift Get(string id)
        {
            return Db.QuerySingle("SELECT * FROM shifts WHERE shift_id = @p0", Map, id);
        }

        public static Shift Open(string cashierName, decimal startCash)
        {
            var shift = new Shift
            {
                ShiftId = "SH_" + Guid.NewGuid().ToString("N").Substring(0, 12),
                CashierName = string.IsNullOrWhiteSpace(cashierName) ? "كاشير" : cashierName.Trim(),
                StartTime = DateTime.Now,
                StartCash = startCash,
                Status = "open",
                BusinessDate = BusinessDate.Key()
            };
            Db.Exec(@"INSERT INTO shifts(shift_id, cashier_name, start_time, start_cash, status, business_date)
                      VALUES(@p0, @p1, @p2, @p3, 'open', @p4)",
                shift.ShiftId, shift.CashierName, shift.StartTime, shift.StartCash, shift.BusinessDate);
            return shift;
        }

        public static void AddMove(string shiftId, string kind, decimal amount, string reason)
        {
            Db.Exec(@"INSERT INTO drawer_moves(id, shift_id, kind, amount, reason, created_at, business_date)
                      VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6)",
                "mv_" + Guid.NewGuid().ToString("N").Substring(0, 10), shiftId, kind, amount, reason ?? "",
                DateTime.Now, BusinessDate.Key());
        }

        public static List<DrawerMove> Moves(string shiftId)
        {
            return Db.Query("SELECT * FROM drawer_moves WHERE shift_id = @p0 ORDER BY created_at", r => new DrawerMove
            {
                Id = Db.S(r, "id"),
                ShiftId = Db.S(r, "shift_id"),
                Kind = Db.S(r, "kind"),
                Amount = Db.D(r, "amount"),
                Reason = Db.S(r, "reason"),
                CreatedAt = Db.Dt(r, "created_at"),
                BusinessDate = Db.S(r, "business_date")
            }, shiftId);
        }

        public static ShiftTotals Totals(Shift shift)
        {
            var totals = new ShiftTotals();
            if (shift == null) return totals;

            totals.SalesTotal = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(line_total - discount + tax_added), 0) FROM sales WHERE shift_id = @p0", shift.ShiftId);
            totals.CashSales = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(line_total - discount + tax_added), 0) FROM sales WHERE shift_id = @p0 AND payment_method = 'cash'", shift.ShiftId);
            totals.TransferSales = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(line_total - discount + tax_added), 0) FROM sales WHERE shift_id = @p0 AND payment_method = 'transfer'", shift.ShiftId);
            // a split invoice carries no single method, so its parts are what the drawer and the bank saw
            totals.CashSales += Db.ScalarDecimal(
                "SELECT COALESCE(SUM(amount), 0) FROM sale_payments WHERE shift_id = @p0 AND method = 'cash'", shift.ShiftId);
            totals.TransferSales += Db.ScalarDecimal(
                "SELECT COALESCE(SUM(amount), 0) FROM sale_payments WHERE shift_id = @p0 AND method = 'transfer'", shift.ShiftId);
            totals.DiscountTotal = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(discount), 0) FROM sales WHERE shift_id = @p0", shift.ShiftId);
            totals.TaxTotal = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(tax), 0) FROM sales WHERE shift_id = @p0", shift.ShiftId);
            totals.ItemsTotal = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(line_total - discount + tax_added), 0) FROM sales WHERE shift_id = @p0 AND kind = 'item'", shift.ShiftId);
            totals.RentalTotal = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(line_total - discount + tax_added), 0) FROM sales WHERE shift_id = @p0 AND kind = 'rental'", shift.ShiftId);
            totals.InvoiceCount = Db.ScalarInt(
                "SELECT COUNT(DISTINCT sale_group_id) FROM sales WHERE shift_id = @p0", shift.ShiftId);

            foreach (var move in Moves(shift.ShiftId))
            {
                if (string.Equals(move.Kind, "in", StringComparison.OrdinalIgnoreCase)) totals.CashIn += move.Amount;
                else totals.CashOut += move.Amount;
            }

            totals.ExpectedDrawer = shift.StartCash + totals.CashSales + totals.CashIn - totals.CashOut;
            return totals;
        }

        /// <summary>
        /// The paper a cashier hands over at the end of a shift: every figure the drawer was counted
        /// against, and the difference, printed the same way a receipt is.
        /// </summary>
        public static ReceiptModel CloseSlip(Shift shift, decimal countedCash)
        {
            return CloseSlip(shift, (decimal?)countedCash);
        }

        /// <summary>
        /// With no count at all the slip says so in words and prints no difference, rather than a
        /// zero that reads like a drawer that matched.
        /// </summary>
        public static ReceiptModel CloseSlip(Shift shift, decimal? countedCash)
        {
            if (shift == null) return null;
            var totals = Totals(shift);
            var slip = new ReceiptModel
            {
                BusinessName = SettingsRepo.CafeName,
                Title = "إغلاق وردية",
                InvoiceNo = shift.StartTime.ToString("yyyy/MM/dd HH:mm") + " - " + DateTime.Now.ToString("HH:mm"),
                ClosedAt = DateTime.Now,
                Cashier = shift.CashierName,
                TableName = "",
                CustomerName = "",
                PaymentMethod = "cash",
                FooterMessage = "",
                SummaryOnly = true,
                Subtotal = countedCash ?? 0m,
                Total = countedCash ?? 0m
            };

            slip.Lines.Add(new ReceiptLine { Name = "رصيد البداية", Quantity = 1m, Price = shift.StartCash, Total = shift.StartCash, Notes = "" });
            slip.Lines.Add(new ReceiptLine { Name = "المبيعات", Quantity = 1m, Price = totals.SalesTotal, Total = totals.SalesTotal, Notes = "" });
            slip.Lines.Add(new ReceiptLine { Name = "كاش", Quantity = 1m, Price = totals.CashSales, Total = totals.CashSales, Notes = "" });
            slip.Lines.Add(new ReceiptLine { Name = "تحويل", Quantity = 1m, Price = totals.TransferSales, Total = totals.TransferSales, Notes = "" });
            slip.Lines.Add(new ReceiptLine { Name = "الخصومات", Quantity = 1m, Price = totals.DiscountTotal, Total = totals.DiscountTotal, Notes = "" });
            if (totals.TaxTotal != 0m)
                slip.Lines.Add(new ReceiptLine { Name = "الضريبة", Quantity = 1m, Price = totals.TaxTotal, Total = totals.TaxTotal, Notes = "" });
            slip.Lines.Add(new ReceiptLine { Name = "عدد الفواتير", Quantity = 1m, Price = totals.InvoiceCount, Total = totals.InvoiceCount, Notes = "" });
            slip.Lines.Add(new ReceiptLine { Name = "إيداع نقدي", Quantity = 1m, Price = totals.CashIn, Total = totals.CashIn, Notes = "" });
            slip.Lines.Add(new ReceiptLine { Name = "سحب نقدي", Quantity = 1m, Price = totals.CashOut, Total = totals.CashOut, Notes = "" });
            slip.Lines.Add(new ReceiptLine { Name = "المتوقع في الدرج", Quantity = 1m, Price = totals.ExpectedDrawer, Total = totals.ExpectedDrawer, Notes = "" });
            if (countedCash.HasValue)
            {
                var counted = countedCash.Value;
                slip.Lines.Add(new ReceiptLine { Name = "المعدود", Quantity = 1m, Price = counted, Total = counted, Notes = "" });
                slip.Lines.Add(new ReceiptLine { Name = "الفرق", Quantity = 1m, Price = counted - totals.ExpectedDrawer, Total = counted - totals.ExpectedDrawer, Notes = "" });
            }
            else
            {
                slip.Lines.Add(new ReceiptLine { Name = "المعدود", Quantity = 1m, Price = 0m, Total = 0m, Notes = "لم تُعد" });
            }
            return slip;
        }

        public static ShiftTotals Close(string shiftId, decimal countedCash)
        {
            var shift = Get(shiftId);
            if (shift == null) throw new InvalidOperationException("الوردية غير موجودة");
            var totals = Totals(shift);

            Db.Exec("UPDATE shifts SET status = 'closed', end_time = @p0, counted_cash = @p1, expected_cash = @p2 WHERE shift_id = @p3",
                DateTime.Now, countedCash, totals.ExpectedDrawer, shiftId);
            return totals;
        }
    }

    public static class SaleRepo
    {
        private static string NextInvoiceNo(SQLiteConnection conn, string businessDate, string now)
        {
            using (var cmd = Db.Cmd(conn, @"INSERT INTO invoice_seq(business_date, last_no) VALUES(@p0, 1)
                                            ON CONFLICT(business_date) DO UPDATE SET last_no = last_no + 1", businessDate))
                cmd.ExecuteNonQuery();

            int last;
            using (var cmd = Db.Cmd(conn, "SELECT last_no FROM invoice_seq WHERE business_date = @p0", businessDate))
                last = Convert.ToInt32(cmd.ExecuteScalar());

            return "INV-" + businessDate.Replace("-", "") + "-" + last.ToString("0000");
        }

        /// <summary>
        /// Closes a table: writes the sale rows, frees the orders, ends the rental and returns the receipt model.
        /// </summary>
        public static ReceiptModel Settle(string tableId, string paymentMethod, decimal discount, Shift shift, string cashierName)
        {
            return SettleCore(tableId, paymentMethod, null, discount, shift, cashierName);
        }

        /// <summary>A table settled in more than one way: the parts must add up to what is still due.</summary>
        public static ReceiptModel SettleSplit(string tableId, IList<SalePart> parts, decimal discount, Shift shift, string cashierName)
        {
            return SettleCore(tableId, "mixed", parts, discount, shift, cashierName);
        }

        private static ReceiptModel SettleCore(string tableId, string paymentMethod, IList<SalePart> parts,
            decimal discount, Shift shift, string cashierName)
        {
            var table = TableRepo.Get(tableId);
            if (table == null) throw new InvalidOperationException("الترابيزة غير موجودة");

            var lines = OrderRepo.ForTable(tableId);
            var rental = RentalRepo.Active(tableId);
            var quote = rental == null ? null : RentalMath.Quote(rental, DateTime.Now);

            if (lines.Count == 0 && rental == null)
                throw new InvalidOperationException("لا يوجد حساب على هذه الترابيزة");

            var subtotal = lines.Sum(l => l.LineTotal) + (quote != null ? quote.Amount : 0m);
            if (discount < 0) discount = 0;
            if (discount > subtotal) discount = subtotal;
            // tax is computed once, on the discounted net, so the receipt's lines add up exactly
            var taxRate = SaleTax.Rate;
            var tax = SaleTax.Amount(subtotal - discount, taxRate);
            var total = subtotal - discount + tax;

            var receipt = new ReceiptModel
            {
                BusinessName = SettingsRepo.CafeName,
                ClosedAt = DateTime.Now,
                Cashier = cashierName ?? (shift != null ? shift.CashierName : ""),
                TableName = table.Name,
                CustomerName = table.CustomerName ?? "",
                PaymentMethod = paymentMethod,
                FooterMessage = SettingsRepo.Footer,
                Subtotal = subtotal,
                Discount = discount,
                Tax = tax,
                TaxRate = taxRate,
                Total = total
            };

            var businessDate = BusinessDate.Key();
            var groupId = "sg_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            var shiftId = shift != null ? shift.ShiftId : null;

            // What the customer already paid on this table, so the settle takes only the rest.
            var prepaid = PaymentRepo.Total(tableId);
            var prepaidCash = PaymentRepo.CashTotal(tableId);
            if (prepaid > total) prepaid = total;
            if (prepaidCash > prepaid) prepaidCash = prepaid;
            receipt.PaidEarlier = prepaid;

            // what is still to be collected on this table, which is what the parts must add up to
            if (parts != null)
            {
                SalePaymentsRepo.Validate(parts, total - prepaid);
                receipt.Parts = new List<SalePart>(parts);
            }

            var needs = StockService.Requirements(
                lines.Where(l => l.ItemId != null && l.Quantity > 0)
                     .Select(l => Tuple.Create(l.ItemId, l.Quantity)).ToList());
            if (needs.Count > 0 && !StockRules.AllowSellingBeyondStock)
            {
                var shortage = StockService.ShortageText(needs);
                if (shortage != null) throw new InvalidOperationException(shortage);
            }

            Db.Tx(conn =>
            {
                var invoiceNo = NextInvoiceNo(conn, businessDate, DateTime.Now.ToString("HH:mm:ss"));
                receipt.InvoiceNo = invoiceNo;
                if (needs.Count > 0) StockService.Apply(conn, needs);

                var categories = new Dictionary<string, string>();
                foreach (var item in ItemRepo.All(false)) categories[item.Id] = item.Category ?? "";

                var grossRows = new List<Tuple<string, decimal, decimal, string, string, string>>(); // name, qty, gross, kind, notes, category
                foreach (var line in lines)
                {
                    string category;
                    if (line.ItemId == null || !categories.TryGetValue(line.ItemId, out category)) category = "";
                    grossRows.Add(Tuple.Create(line.ItemName, line.Quantity, line.LineTotal, "item", line.Notes, category));
                }
                if (rental != null)
                    grossRows.Add(Tuple.Create("إيجار " + table.Name + " (" + RentalMath.TypeLabel(rental.RentalType) + ")",
                        1m, quote.Amount, "rental", "", "إيجار"));

                var grossSum = grossRows.Sum(r => r.Item3);
                WriteRows(conn, receipt, invoiceNo, groupId, tableId, table.Name, table.CustomerName ?? "",
                    grossRows, discount, grossSum, paymentMethod, businessDate, shiftId, taxRate, tax);
                SalePaymentsRepo.Write(conn, groupId, invoiceNo, parts, businessDate, shiftId);

                using (var cmd = Db.Cmd(conn, "DELETE FROM order_lines WHERE table_id = @p0", tableId))
                    cmd.ExecuteNonQuery();
                if (rental != null) RentalRepo.Close(conn, rental.Id);
                using (var cmd = Db.Cmd(conn, "UPDATE cafe_tables SET customer_name = '', updated_at = @p0 WHERE id = @p1", DateTime.Now, tableId))
                    cmd.ExecuteNonQuery();

                if (prepaid > 0m)
                {
                    using (var cmd = Db.Cmd(conn, "DELETE FROM table_payments WHERE table_id = @p0", tableId))
                        cmd.ExecuteNonQuery();
                    // The cash came in earlier as a prepayment; take it back out of the drawer now so
                    // the sale is counted once and the drawer still balances.
                    if (prepaidCash > 0m && shiftId != null)
                    {
                        using (var cmd = Db.Cmd(conn, @"INSERT INTO drawer_moves(id, shift_id, kind, amount, reason, created_at, business_date)
                                                         VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6)",
                            "mv_" + Guid.NewGuid().ToString("N").Substring(0, 10), shiftId, "out", prepaidCash,
                            "دفعة مقدمة استُخدمت في تحصيل " + table.Name, DateTime.Now, businessDate))
                            cmd.ExecuteNonQuery();
                    }
                }
            });

            return receipt;
        }

        /// <summary>
        /// One money path for every sale: the discount is split across the rows and each row is
        /// written the same way whether it came from a table or straight over the counter.
        /// </summary>
        private static void WriteRows(SQLiteConnection conn, ReceiptModel receipt, string invoiceNo, string groupId,
            string tableId, string tableName, string customerName,
            List<Tuple<string, decimal, decimal, string, string, string>> grossRows, decimal discount, decimal grossSum,
            string paymentMethod, string businessDate, string shiftId, decimal taxRate, decimal tax)
        {
            var remainingDiscount = discount;
            var remainingTax = tax;
            for (int i = 0; i < grossRows.Count; i++)
            {
                var row = grossRows[i];
                decimal rowDiscount;
                if (i == grossRows.Count - 1) rowDiscount = remainingDiscount;
                else if (grossSum <= 0) rowDiscount = 0;
                else rowDiscount = Math.Round(discount * (row.Item3 / grossSum), 2);
                if (rowDiscount > remainingDiscount) rowDiscount = remainingDiscount;
                remainingDiscount -= rowDiscount;

                // the tax is one amount for the sale; rows carry their share so reports can total it,
                // and the last row takes the remainder so the shares add up to the exact amount
                decimal rowTax;
                if (i == grossRows.Count - 1) rowTax = remainingTax;
                else if (grossSum <= 0) rowTax = 0;
                else rowTax = Math.Round(tax * (row.Item3 / grossSum), 2);
                if (rowTax > remainingTax) rowTax = remainingTax;
                remainingTax -= rowTax;

                using (var cmd = Db.Cmd(conn, @"INSERT INTO sales(id, invoice_no, sale_group_id, table_id, table_name, item_name, price, quantity,
                                                 line_total, kind, payment_method, customer_name, discount, tax, tax_rate, tax_added,
                                                 business_date, closed_at, shift_id, category)
                                               VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12, @p13, @p14, @p15,
                                                      @p16, @p17, @p18, @p19)",
                    "sale_" + Guid.NewGuid().ToString("N").Substring(0, 12), invoiceNo, groupId, tableId, tableName,
                    row.Item1, row.Item2 <= 0 ? 0m : row.Item3 / row.Item2, row.Item2, row.Item3, row.Item4,
                    paymentMethod, customerName, rowDiscount, rowTax, taxRate, rowTax, businessDate, DateTime.Now, shiftId, row.Item6))
                    cmd.ExecuteNonQuery();

                receipt.Lines.Add(new ReceiptLine
                {
                    Name = row.Item1,
                    Quantity = row.Item2,
                    Price = row.Item2 <= 0 ? row.Item3 : Math.Round(row.Item3 / row.Item2, 2),
                    Total = row.Item3,
                    Notes = row.Item5
                });
            }
        }

        /// <summary>
        /// A counter sale with no table: takeaway or a quick order at the till. It writes the same
        /// sale rows as a table settlement, with no table, so the day's totals and every report see
        /// it as a counter sale and nothing is left behind on a hidden table.
        /// </summary>
        public static ReceiptModel SettleCounter(IList<OrderLine> lines, string paymentMethod, decimal discount,
            Shift shift, string cashierName, string customerName)
        {
            return SettleCounterCore(lines, paymentMethod, null, discount, shift, cashierName, customerName);
        }

        /// <summary>A counter sale paid in more than one way; the parts must add up to the invoice.</summary>
        public static ReceiptModel SettleCounterSplit(IList<OrderLine> lines, IList<SalePart> parts, decimal discount,
            Shift shift, string cashierName, string customerName)
        {
            return SettleCounterCore(lines, "mixed", parts, discount, shift, cashierName, customerName);
        }

        private static ReceiptModel SettleCounterCore(IList<OrderLine> lines, string paymentMethod, IList<SalePart> parts,
            decimal discount, Shift shift, string cashierName, string customerName)
        {
            if (lines == null || lines.Count == 0)
                throw new InvalidOperationException("لا يوجد أصناف في الفاتورة");

            var subtotal = lines.Sum(l => l.LineTotal);
            if (discount < 0) discount = 0;
            if (discount > subtotal) discount = subtotal;
            var taxRate = SaleTax.Rate;
            var tax = SaleTax.Amount(subtotal - discount, taxRate);
            var total = subtotal - discount + tax;

            var receipt = new ReceiptModel
            {
                BusinessName = SettingsRepo.CafeName,
                ClosedAt = DateTime.Now,
                Cashier = cashierName ?? (shift != null ? shift.CashierName : ""),
                TableName = "بيع كاشير",
                CustomerName = customerName ?? "",
                PaymentMethod = paymentMethod,
                FooterMessage = SettingsRepo.Footer,
                Subtotal = subtotal,
                Discount = discount,
                Tax = tax,
                TaxRate = taxRate,
                Total = total
            };

            if (parts != null)
            {
                SalePaymentsRepo.Validate(parts, total);
                receipt.Parts = new List<SalePart>(parts);
            }

            var businessDate = BusinessDate.Key();
            var groupId = "sg_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            var shiftId = shift != null ? shift.ShiftId : null;

            var needs = StockService.Requirements(
                lines.Where(l => l.ItemId != null && l.Quantity > 0)
                     .Select(l => Tuple.Create(l.ItemId, l.Quantity)).ToList());
            if (needs.Count > 0 && !StockRules.AllowSellingBeyondStock)
            {
                var shortage = StockService.ShortageText(needs);
                if (shortage != null) throw new InvalidOperationException(shortage);
            }

            Db.Tx(conn =>
            {
                var invoiceNo = NextInvoiceNo(conn, businessDate, DateTime.Now.ToString("HH:mm:ss"));
                receipt.InvoiceNo = invoiceNo;
                if (needs.Count > 0) StockService.Apply(conn, needs);

                var categories = new Dictionary<string, string>();
                foreach (var item in ItemRepo.All(false)) categories[item.Id] = item.Category ?? "";

                var grossRows = new List<Tuple<string, decimal, decimal, string, string, string>>();
                foreach (var line in lines)
                {
                    string category;
                    if (line.ItemId == null || !categories.TryGetValue(line.ItemId, out category)) category = "";
                    grossRows.Add(Tuple.Create(line.ItemName, line.Quantity, line.LineTotal, "item", line.Notes ?? "", category));
                }

                var grossSum = grossRows.Sum(r => r.Item3);
                WriteRows(conn, receipt, invoiceNo, groupId, null, "بيع كاشير", customerName ?? "",
                    grossRows, discount, grossSum, paymentMethod, businessDate, shiftId, taxRate, tax);
                SalePaymentsRepo.Write(conn, groupId, invoiceNo, parts, businessDate, shiftId);
            });

            return receipt;
        }
    }
    public class ReturnLineRequest
    {
        public string ItemName { get; set; }
        public decimal Quantity { get; set; }
    }

    public class ReturnResult
    {
        public string InvoiceNo { get; set; }
        public string TableName { get; set; }
        public string PaymentMethod { get; set; }
        public string Reason { get; set; }
        public decimal Total { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public List<ReceiptLine> Lines { get; set; }

        public ReturnResult()
        {
            Lines = new List<ReceiptLine>();
            Reason = "";
            TableName = "";
            PaymentMethod = "cash";
        }
    }

    /// <summary>
    /// One place for the tax rule: the rate comes from settings, the amount is computed once on the
    /// net of the whole sale so the printed lines always add up to the total, and the rate is stored
    /// on every row so an old invoice keeps the rate it was sold under.
    /// </summary>
    public static class SaleTax
    {
        public static bool Enabled
        {
            get { return SettingsRepo.Get("tax_enabled", "0") == "1"; }
        }

        public static decimal Rate
        {
            get
            {
                if (!Enabled) return 0m;
                var text = SettingsRepo.Get("tax_percent", "0");
                decimal rate;
                if (!decimal.TryParse(text, System.Globalization.NumberStyles.Any,
                        System.Globalization.CultureInfo.InvariantCulture, out rate)) return 0m;
                if (rate < 0m) return 0m;
                if (rate > 100m) return 100m;
                return rate;
            }
        }

        /// <summary>Discounts can be turned off for a shop that never gives one.</summary>
        public static bool DiscountEnabled
        {
            get { return SettingsRepo.Get("discount_enabled", "1") == "1"; }
        }

        /// <summary>The default discount amount for a sale, from the default percentage.</summary>
        public static decimal DefaultDiscount(decimal subtotal)
        {
            if (!DiscountEnabled || subtotal <= 0m) return 0m;
            var text = SettingsRepo.Get("discount_default_percent", "0");
            decimal pct;
            if (!decimal.TryParse(text, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out pct)) return 0m;
            if (pct <= 0m) return 0m;
            if (pct > 100m) pct = 100m;
            return Math.Round(subtotal * pct / 100m, 2);
        }

        /// <summary>The tax on a net amount, rounded once. Zero when the switch is off.</summary>
        public static decimal Amount(decimal net, decimal rate)
        {
            if (rate <= 0m || net <= 0m) return 0m;
            return Math.Round(net * rate / 100m, 2);
        }
    }

    /// <summary>
    /// A return is a sale in reverse: the same rows, written with a negative quantity on the same
    /// invoice, so the day's total, the payment method totals and every report net out without a
    /// second money path. Stock goes back to the shelf the same way it left it.
    /// </summary>
    public static class ReturnRepo
    {
        public class SoldLine
        {
            public string ItemName { get; set; }
            public decimal Quantity { get; set; }
            public decimal Price { get; set; }
            public string Category { get; set; }
            public string TableId { get; set; }
            public string TableName { get; set; }
            public string PaymentMethod { get; set; }
            public string CustomerName { get; set; }
            public string GroupId { get; set; }
        }

        private class BasisRow
        {
            public string Name { get; set; }
            public decimal Qty { get; set; }
            public decimal Disc { get; set; }
            public decimal Tax { get; set; }
            public decimal RetQty { get; set; }
            public decimal RetDisc { get; set; }
            public decimal RetTax { get; set; }
            public decimal Rate { get; set; }
        }

        private static SoldLine Map(SQLiteDataReader r)
        {
            return new SoldLine
            {
                ItemName = r.GetString(0),
                Quantity = Convert.ToDecimal(r.GetDouble(1)),
                Price = Convert.ToDecimal(r.GetDouble(2)),
                Category = r.IsDBNull(3) ? "" : r.GetString(3),
                TableId = r.IsDBNull(4) ? null : r.GetString(4),
                TableName = r.IsDBNull(5) ? "" : r.GetString(5),
                PaymentMethod = r.IsDBNull(6) ? "cash" : r.GetString(6),
                CustomerName = r.IsDBNull(7) ? "" : r.GetString(7),
                GroupId = r.IsDBNull(8) ? null : r.GetString(8)
            };
        }

        /// <summary>What is still on the invoice: the sale rows minus the return rows already taken off it.</summary>
        public static List<SoldLine> Remaining(string invoiceNo)
        {
            return Db.Query<SoldLine>(@"SELECT item_name, SUM(quantity), MAX(price), MAX(category), MAX(table_id),
                                               MAX(table_name), MAX(payment_method), MAX(customer_name), MAX(sale_group_id)
                                        FROM sales WHERE invoice_no = @p0 GROUP BY item_name
                                        HAVING SUM(quantity) > 0 ORDER BY item_name", Map, invoiceNo);
        }

        public static List<SoldLine> All(string invoiceNo)
        {
            return Db.Query<SoldLine>(@"SELECT item_name, SUM(quantity), MAX(price), MAX(category), MAX(table_id),
                                               MAX(table_name), MAX(payment_method), MAX(customer_name), MAX(sale_group_id)
                                        FROM sales WHERE invoice_no = @p0 GROUP BY item_name ORDER BY item_name", Map, invoiceNo);
        }

        public static ReturnResult Return(string invoiceNo, IList<ReturnLineRequest> requests, string reason, Shift shift)
        {
            if (string.IsNullOrEmpty(invoiceNo)) throw new InvalidOperationException("اختر فاتورة أولاً");
            if (requests == null || requests.Count == 0) throw new InvalidOperationException("اختر صنفاً واحداً على الأقل");
            var sold = Remaining(invoiceNo);
            if (sold.Count == 0) throw new InvalidOperationException("لا يوجد ما يمكن استرجاعه في هذه الفاتورة");

            var picked = new List<Tuple<SoldLine, decimal>>();
            foreach (var req in requests)
            {
                if (req == null || req.Quantity <= 0) continue;
                SoldLine line = null;
                foreach (var s in sold) if (s.ItemName == req.ItemName) { line = s; break; }
                if (line == null) throw new InvalidOperationException("الصنف " + req.ItemName + " لم يعد على الفاتورة");
                if (req.Quantity > line.Quantity)
                    throw new InvalidOperationException("الكمية المرتجعة أكبر من المتبقي في الفاتورة");
                picked.Add(Tuple.Create(line, req.Quantity));
            }
            if (picked.Count == 0) throw new InvalidOperationException("اختر كمية أكبر من صفر");

            // what the invoice already carried per item, so a return gives back the net the customer
            // actually paid (discount taken off, tax added on) and leaves nothing behind in the totals
            var basis = new Dictionary<string, decimal[]>();
            foreach (var b in Db.Query<BasisRow>(@"SELECT item_name,
                        SUM(CASE WHEN kind <> 'return' THEN quantity ELSE 0 END) AS qty,
                        SUM(CASE WHEN kind <> 'return' THEN discount ELSE 0 END) AS disc,
                        SUM(CASE WHEN kind <> 'return' THEN tax ELSE 0 END) AS tax,
                        SUM(CASE WHEN kind = 'return' THEN -quantity ELSE 0 END) AS ret_qty,
                        SUM(CASE WHEN kind = 'return' THEN -discount ELSE 0 END) AS ret_disc,
                        SUM(CASE WHEN kind = 'return' THEN -tax ELSE 0 END) AS ret_tax,
                        MAX(tax_rate) AS rate
                    FROM sales WHERE invoice_no = @p0 GROUP BY item_name",
                    r => new BasisRow
                    {
                        Name = Db.S(r, "item_name"),
                        Qty = Db.D(r, "qty"),
                        Disc = Db.D(r, "disc"),
                        Tax = Db.D(r, "tax"),
                        RetQty = Db.D(r, "ret_qty"),
                        RetDisc = Db.D(r, "ret_disc"),
                        RetTax = Db.D(r, "ret_tax"),
                        Rate = Db.D(r, "rate")
                    }, invoiceNo))
            {
                basis[b.Name] = new[] { b.Qty, b.Disc, b.Tax, b.RetQty, b.RetDisc, b.RetTax, b.Rate };
            }

            var result = new ReturnResult { InvoiceNo = invoiceNo, Reason = reason ?? "" };
            result.TableName = picked[0].Item1.TableName;
            result.PaymentMethod = picked[0].Item1.PaymentMethod;

            var shares = new Dictionary<string, decimal[]>();   // item -> [discount, tax, rate]
            decimal total = 0m;
            foreach (var pair in picked)
            {
                var amount = Math.Round(pair.Item1.Price * pair.Item2, 2);
                decimal discShare = 0m, taxShare = 0m, rate = 0m;
                decimal[] b;
                if (basis.TryGetValue(pair.Item1.ItemName, out b))
                {
                    rate = b[6];
                    var remainingQty = b[0] - b[3];
                    var remainingDisc = b[1] - b[4];
                    var remainingTax = b[2] - b[5];
                    if (remainingDisc < 0m) remainingDisc = 0m;
                    if (remainingTax < 0m) remainingTax = 0m;
                    if (pair.Item2 >= remainingQty || remainingQty <= 0m)
                    {
                        discShare = remainingDisc;
                        taxShare = remainingTax;
                    }
                    else
                    {
                        discShare = Math.Round(remainingDisc * pair.Item2 / remainingQty, 2);
                        taxShare = Math.Round(remainingTax * pair.Item2 / remainingQty, 2);
                        if (discShare > remainingDisc) discShare = remainingDisc;
                        if (taxShare > remainingTax) taxShare = remainingTax;
                    }
                }
                shares[pair.Item1.ItemName] = new[] { discShare, taxShare, rate };
                total += amount - discShare + taxShare;
            }
            result.Total = total;
            result.Tax = 0m;
            foreach (var pair in picked) result.Tax += shares[pair.Item1.ItemName][1];
            result.Discount = 0m;
            foreach (var pair in picked) result.Discount += shares[pair.Item1.ItemName][0];

            // Stock needs are read before the transaction opens, so the write stays one short lock.
            var restore = new List<Need>();
            foreach (var pair in picked)
            {
                var itemId = Db.ScalarString("SELECT id FROM items WHERE name = @p0 LIMIT 1", pair.Item1.ItemName);
                if (string.IsNullOrEmpty(itemId)) continue;
                restore.AddRange(RecipeRepo.Requirements(itemId, pair.Item2));
            }

            // a split invoice is refunded the way it was taken: each part gets its share back
            var refundParts = SalePaymentsRepo.Refund(SalePaymentsRepo.ForGroup(picked[0].Item1.GroupId), total);

            var businessDate = BusinessDate.Key();
            var shiftId = shift != null ? shift.ShiftId : null;
            Db.Tx(conn =>
            {
                SalePaymentsRepo.Write(conn, picked[0].Item1.GroupId, invoiceNo, refundParts, businessDate, shiftId);
                foreach (var pair in picked)
                {
                    var line = pair.Item1;
                    var qty = pair.Item2;
                    var amount = Math.Round(line.Price * qty, 2);
                    var share = shares[line.ItemName];
                    using (var cmd = Db.Cmd(conn, @"INSERT INTO sales(id, invoice_no, sale_group_id, table_id, table_name, item_name, price, quantity,
                                                     line_total, kind, payment_method, customer_name, discount, tax, tax_rate, tax_added,
                                                     business_date, closed_at, shift_id, category, notes)
                                                   VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12, @p13, @p14, @p15,
                                                          @p16, @p17, @p18, @p19, @p20)",
                        "ret_" + Guid.NewGuid().ToString("N").Substring(0, 12), invoiceNo, line.GroupId, line.TableId, line.TableName,
                        line.ItemName, line.Price, -qty, -amount, "return", line.PaymentMethod, line.CustomerName ?? "",
                        -share[0], -share[1], share[2], -share[1], businessDate, DateTime.Now, shiftId, line.Category ?? "", reason ?? ""))
                        cmd.ExecuteNonQuery();

                    result.Lines.Add(new ReceiptLine
                    {
                        Name = line.ItemName,
                        Quantity = qty,
                        Price = line.Price,
                        Total = amount,
                        Notes = reason ?? ""
                    });
                }

                if (restore.Count > 0) StockService.Restore(conn, restore, "استرجاع " + invoiceNo);
            });

            return result;
        }

        /// <summary>
        /// The slip the cashier hands over for a return: the same layout as the sale it reverses,
        /// titled as a return, so the drawer and the customer's paper agree.
        /// </summary>
        public static ReceiptModel ReceiptFor(ReturnResult result, Shift shift)
        {
            if (result == null) return null;
            var receipt = new ReceiptModel
            {
                BusinessName = SettingsRepo.CafeName,
                Title = "إيصال استرجاع",
                InvoiceNo = result.InvoiceNo,
                ClosedAt = DateTime.Now,
                Cashier = shift != null ? shift.CashierName : "",
                TableName = result.TableName,
                CustomerName = "",
                PaymentMethod = result.PaymentMethod,
                FooterMessage = SettingsRepo.Footer,
                Subtotal = result.Total + result.Discount - result.Tax,
                Discount = result.Discount,
                Tax = result.Tax,
                Total = result.Total
            };
            foreach (var line in result.Lines) receipt.Lines.Add(line);
            return receipt;
        }

        /// <summary>The invoices of a day, newest first, for the return screen.</summary>
        public static List<NameTotal> InvoicesOfDay(string from, string to)
        {
            return Db.Query<NameTotal>(@"SELECT invoice_no, COALESCE(SUM(line_total - discount + tax_added), 0)
                                         FROM sales WHERE business_date >= @p0 AND business_date <= @p1
                                         GROUP BY invoice_no ORDER BY MAX(closed_at) DESC LIMIT 200",
                r => new NameTotal { Name = r.GetString(0), Total = Convert.ToDecimal(r.GetDouble(1)) }, from, to);
        }
    }

    public class TablePayment
    {
        public string Id { get; set; }
        public string TableId { get; set; }
        public decimal Amount { get; set; }
        public string Method { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>
    /// Money a customer pays before the table is closed. It is cash in the drawer the moment it is
    /// taken, and it comes back out when the table settles, so the sale is counted once and the
    /// balance on the table is what everyone sees.
    /// </summary>
    public static class PaymentRepo
    {
        private static TablePayment Map(SQLiteDataReader r)
        {
            return new TablePayment
            {
                Id = Db.S(r, "id"),
                TableId = Db.S(r, "table_id"),
                Amount = Db.DNull(r, "amount") ?? 0m,
                Method = Db.S(r, "method"),
                CreatedAt = Db.Dt(r, "created_at")
            };
        }

        public static List<TablePayment> ForTable(string tableId)
        {
            return Db.Query("SELECT * FROM table_payments WHERE table_id = @p0 ORDER BY created_at", Map, tableId);
        }

        public static decimal Total(string tableId)
        {
            return Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM table_payments WHERE table_id = @p0", tableId);
        }

        public static decimal CashTotal(string tableId)
        {
            return Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM table_payments WHERE table_id = @p0 AND method = 'cash'", tableId);
        }

        public static decimal Due(string tableId)
        {
            var lines = OrderRepo.ForTable(tableId);
            var due = 0m;
            foreach (var line in lines) due += line.LineTotal;
            return due - Total(tableId);
        }

        public static void Take(string tableId, decimal amount, string method, Shift shift)
        {
            if (string.IsNullOrEmpty(tableId)) throw new InvalidOperationException("اختر ترابيزة أولاً");
            if (amount <= 0m) throw new InvalidOperationException("أدخل مبلغاً أكبر من صفر");
            var due = Due(tableId);
            if (due <= 0m) throw new InvalidOperationException("لا يوجد حساب على هذه الترابيزة");
            if (amount > due) throw new InvalidOperationException("المبلغ أكبر من المتبقي على الترابيزة: " + due.ToString("0.00"));

            var table = TableRepo.Get(tableId);
            var name = table != null ? table.Name : "";
            var shiftId = shift != null ? shift.ShiftId : null;
            var businessDate = BusinessDate.Key();
            if (string.IsNullOrEmpty(method)) method = "cash";

            Db.Tx(conn =>
            {
                using (var cmd = Db.Cmd(conn, @"INSERT INTO table_payments(id, table_id, amount, method, shift_id, business_date, created_at)
                                                VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6)",
                    "tp_" + Guid.NewGuid().ToString("N").Substring(0, 12), tableId, amount, method, shiftId, businessDate, DateTime.Now))
                    cmd.ExecuteNonQuery();

                if (shiftId != null && string.Equals(method, "cash", StringComparison.OrdinalIgnoreCase))
                {
                    using (var cmd = Db.Cmd(conn, @"INSERT INTO drawer_moves(id, shift_id, kind, amount, reason, created_at, business_date)
                                                     VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6)",
                        "mv_" + Guid.NewGuid().ToString("N").Substring(0, 10), shiftId, "in", amount,
                        "دفعة مقدمة " + name, DateTime.Now, businessDate))
                        cmd.ExecuteNonQuery();
                }
            });
        }
    }
}
