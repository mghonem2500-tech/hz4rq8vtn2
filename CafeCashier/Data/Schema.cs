using System;
using System.Data.SQLite;
using System.Globalization;

namespace CafeCashier.Data
{
    public static class Schema
    {
        public const int Version = 1;

        private const string Ddl = @"
CREATE TABLE IF NOT EXISTS meta (
    key TEXT PRIMARY KEY,
    value TEXT
);
CREATE TABLE IF NOT EXISTS cafe_tables (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    type TEXT NOT NULL DEFAULT 'regular',
    section TEXT NOT NULL DEFAULT 'main',
    capacity INTEGER NOT NULL DEFAULT 4,
    customer_name TEXT,
    sort_order INTEGER NOT NULL DEFAULT 0,
    is_active INTEGER NOT NULL DEFAULT 1,
    created_at TEXT,
    updated_at TEXT
);
CREATE TABLE IF NOT EXISTS sections (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    sort_order INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS items (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    price REAL NOT NULL DEFAULT 0,
    category TEXT NOT NULL DEFAULT '',
    sort_order INTEGER NOT NULL DEFAULT 0,
    is_active INTEGER NOT NULL DEFAULT 1,
    created_at TEXT,
    updated_at TEXT
);
CREATE TABLE IF NOT EXISTS order_lines (
    id TEXT PRIMARY KEY,
    table_id TEXT NOT NULL,
    item_id TEXT,
    item_name TEXT NOT NULL,
    price REAL NOT NULL DEFAULT 0,
    quantity REAL NOT NULL DEFAULT 1,
    notes TEXT,
    created_at TEXT NOT NULL,
    shift_id TEXT,
    business_date TEXT,
    state TEXT NOT NULL DEFAULT 'new',
    state_at TEXT
);
CREATE TABLE IF NOT EXISTS rentals (
    id TEXT PRIMARY KEY,
    table_id TEXT NOT NULL,
    rental_type TEXT NOT NULL,
    start_time TEXT NOT NULL,
    duration_seconds INTEGER NOT NULL DEFAULT 0,
    price REAL NOT NULL DEFAULT 0,
    rate_30 REAL NOT NULL DEFAULT 0,
    rate_60 REAL NOT NULL DEFAULT 0,
    rate_open REAL NOT NULL DEFAULT 0,
    status TEXT NOT NULL DEFAULT 'active',
    shift_id TEXT,
    business_date TEXT,
    closed_at TEXT
);
CREATE TABLE IF NOT EXISTS shifts (
    shift_id TEXT PRIMARY KEY,
    cashier_name TEXT NOT NULL,
    start_time TEXT NOT NULL,
    end_time TEXT,
    start_cash REAL NOT NULL DEFAULT 0,
    counted_cash REAL,
    expected_cash REAL,
    status TEXT NOT NULL DEFAULT 'open',
    business_date TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS drawer_moves (
    id TEXT PRIMARY KEY,
    shift_id TEXT NOT NULL,
    kind TEXT NOT NULL,
    amount REAL NOT NULL DEFAULT 0,
    reason TEXT,
    created_at TEXT NOT NULL,
    business_date TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS users (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    username TEXT,
    pin TEXT,
    role TEXT NOT NULL DEFAULT 'cashier',
    permissions TEXT,
    is_active INTEGER NOT NULL DEFAULT 1,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS payroll (
    id TEXT PRIMARY KEY,
    user_id TEXT,
    kind TEXT NOT NULL,
    amount REAL NOT NULL DEFAULT 0,
    business_date TEXT NOT NULL,
    notes TEXT,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS materials (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    unit TEXT,
    stock REAL NOT NULL DEFAULT 0,
    low_stock REAL NOT NULL DEFAULT 0,
    cost REAL NOT NULL DEFAULT 0,
    is_active INTEGER NOT NULL DEFAULT 1,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS stock_moves (
    id TEXT PRIMARY KEY,
    material_id TEXT,
    material_name TEXT,
    delta REAL NOT NULL DEFAULT 0,
    balance REAL NOT NULL DEFAULT 0,
    unit TEXT DEFAULT '',
    kind TEXT NOT NULL DEFAULT 'adjust',
    reason TEXT,
    business_date TEXT NOT NULL,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS recipes (
    id TEXT PRIMARY KEY,
    item_id TEXT NOT NULL,
    material_id TEXT NOT NULL,
    qty REAL NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS suppliers (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    phone TEXT,
    notes TEXT,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS purchases (
    id TEXT PRIMARY KEY,
    invoice_no TEXT,
    supplier_id TEXT,
    business_date TEXT NOT NULL,
    total REAL NOT NULL DEFAULT 0,
    paid REAL NOT NULL DEFAULT 0,
    notes TEXT,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS purchase_lines (
    id TEXT PRIMARY KEY,
    purchase_id TEXT NOT NULL,
    material_id TEXT NOT NULL,
    material_name TEXT,
    qty REAL NOT NULL DEFAULT 0,
    unit_cost REAL NOT NULL DEFAULT 0,
    line_total REAL NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS supplier_payments (
    id TEXT PRIMARY KEY,
    supplier_id TEXT,
    amount REAL NOT NULL DEFAULT 0,
    method TEXT NOT NULL DEFAULT 'cash',
    business_date TEXT NOT NULL,
    notes TEXT,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS purchase_returns (
    id TEXT PRIMARY KEY,
    purchase_id TEXT,
    supplier_id TEXT,
    business_date TEXT NOT NULL,
    total REAL NOT NULL DEFAULT 0,
    notes TEXT,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS purchase_return_lines (
    id TEXT PRIMARY KEY,
    return_id TEXT NOT NULL,
    material_id TEXT,
    material_name TEXT,
    qty REAL NOT NULL DEFAULT 0,
    unit_cost REAL NOT NULL DEFAULT 0,
    line_total REAL NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS expenses (
    id TEXT PRIMARY KEY,
    category TEXT,
    description TEXT,
    amount REAL NOT NULL DEFAULT 0,
    business_date TEXT NOT NULL,
    shift_id TEXT,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS treasury_moves (
    id TEXT PRIMARY KEY,
    kind TEXT NOT NULL,
    amount REAL NOT NULL DEFAULT 0,
    reason TEXT,
    business_date TEXT NOT NULL,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS sales (
    id TEXT PRIMARY KEY,
    invoice_no TEXT,
    sale_group_id TEXT,
    table_id TEXT,
    table_name TEXT,
    item_name TEXT NOT NULL,
    price REAL NOT NULL DEFAULT 0,
    quantity REAL NOT NULL DEFAULT 1,
    line_total REAL NOT NULL DEFAULT 0,
    kind TEXT NOT NULL DEFAULT 'item',
    payment_method TEXT NOT NULL DEFAULT 'cash',
    customer_name TEXT,
    discount REAL NOT NULL DEFAULT 0,
    tax REAL NOT NULL DEFAULT 0,
    tax_rate REAL NOT NULL DEFAULT 0,
    tax_added REAL NOT NULL DEFAULT 0,
    business_date TEXT NOT NULL,
    closed_at TEXT NOT NULL,
    shift_id TEXT,
    category TEXT DEFAULT '',
    notes TEXT DEFAULT ''
);
CREATE TABLE IF NOT EXISTS sale_payments (
    id TEXT PRIMARY KEY,
    sale_group_id TEXT,
    invoice_no TEXT,
    method TEXT NOT NULL DEFAULT 'cash',
    amount REAL NOT NULL DEFAULT 0,
    business_date TEXT NOT NULL,
    shift_id TEXT,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS invoice_seq (
    business_date TEXT PRIMARY KEY,
    last_no INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS table_payments (
    id TEXT PRIMARY KEY,
    table_id TEXT NOT NULL,
    amount REAL NOT NULL DEFAULT 0,
    method TEXT NOT NULL DEFAULT 'cash',
    shift_id TEXT,
    business_date TEXT NOT NULL,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS settings (
    key TEXT PRIMARY KEY,
    value TEXT
);
CREATE TABLE IF NOT EXISTS net_ops (
    cid TEXT PRIMARY KEY,
    at TEXT
);
CREATE TABLE IF NOT EXISTS net_devices (
    id TEXT PRIMARY KEY,
    user_id TEXT NOT NULL,
    name TEXT,
    created_at TEXT,
    last_seen TEXT
);
CREATE TABLE IF NOT EXISTS customers (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    phone TEXT,
    points REAL NOT NULL DEFAULT 0,
    notes TEXT,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS customer_points (
    id TEXT PRIMARY KEY,
    customer_id TEXT NOT NULL,
    delta REAL NOT NULL DEFAULT 0,
    balance REAL NOT NULL DEFAULT 0,
    reason TEXT,
    sale_group_id TEXT,
    business_date TEXT NOT NULL,
    created_at TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_customer_points_customer ON customer_points(customer_id);
CREATE INDEX IF NOT EXISTS ix_customers_phone ON customers(phone);
CREATE TABLE IF NOT EXISTS manager_receipts (
    id TEXT PRIMARY KEY,
    business_date TEXT NOT NULL,
    amount REAL NOT NULL DEFAULT 0,
    note TEXT,
    user_name TEXT,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS consumption_limits (
    user_id TEXT PRIMARY KEY,
    daily_limit REAL NOT NULL DEFAULT 0,
    updated_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS consumption (
    id TEXT PRIMARY KEY,
    user_id TEXT,
    material_id TEXT,
    material_name TEXT,
    qty REAL NOT NULL DEFAULT 0,
    unit TEXT,
    unit_cost REAL NOT NULL DEFAULT 0,
    total REAL NOT NULL DEFAULT 0,
    business_date TEXT NOT NULL,
    notes TEXT,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS audit_log (
    id TEXT PRIMARY KEY,
    at TEXT NOT NULL,
    user_name TEXT,
    section TEXT,
    action TEXT,
    details TEXT
);
CREATE INDEX IF NOT EXISTS ix_order_lines_table ON order_lines(table_id);
CREATE INDEX IF NOT EXISTS ix_rentals_table ON rentals(table_id, status);
CREATE INDEX IF NOT EXISTS ix_sales_business_date ON sales(business_date);
CREATE INDEX IF NOT EXISTS ix_sales_shift ON sales(shift_id);
CREATE INDEX IF NOT EXISTS ix_moves_shift ON drawer_moves(shift_id);
CREATE INDEX IF NOT EXISTS ix_table_payments ON table_payments(table_id);
CREATE INDEX IF NOT EXISTS ix_expenses_date ON expenses(business_date);
CREATE INDEX IF NOT EXISTS ix_treasury_date ON treasury_moves(business_date);
CREATE INDEX IF NOT EXISTS ix_recipes_item ON recipes(item_id);
CREATE INDEX IF NOT EXISTS ix_stock_moves_date ON stock_moves(business_date);
CREATE INDEX IF NOT EXISTS ix_stock_moves_material ON stock_moves(material_id);
CREATE INDEX IF NOT EXISTS ix_payroll_user ON payroll(user_id);
CREATE INDEX IF NOT EXISTS ix_payroll_date ON payroll(business_date);
CREATE INDEX IF NOT EXISTS ix_purchases_date ON purchases(business_date);
CREATE INDEX IF NOT EXISTS ix_supplier_payments_date ON supplier_payments(business_date);
CREATE INDEX IF NOT EXISTS ix_purchase_returns_date ON purchase_returns(business_date);
CREATE INDEX IF NOT EXISTS ix_purchases_supplier ON purchases(supplier_id);
CREATE INDEX IF NOT EXISTS ix_plines_purchase ON purchase_lines(purchase_id);
";

        public static void Ensure(SQLiteConnection conn)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = Ddl;
                cmd.ExecuteNonQuery();
            }

            EnsureColumn(conn, "sales", "category", "TEXT DEFAULT ''");
            EnsureColumn(conn, "sales", "notes", "TEXT DEFAULT ''");
            EnsureColumn(conn, "sales", "tax", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(conn, "sales", "tax_rate", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(conn, "sales", "tax_added", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(conn, "stock_moves", "balance", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(conn, "stock_moves", "unit", "TEXT DEFAULT ''");
            EnsureColumn(conn, "order_lines", "state", "TEXT NOT NULL DEFAULT 'new'");
            EnsureColumn(conn, "order_lines", "state_at", "TEXT");
            EnsureColumn(conn, "expenses", "supplier_payment_id", "TEXT");
            EnsureColumn(conn, "treasury_moves", "payment_id", "TEXT");
            EnsureColumn(conn, "purchase_lines", "unit", "TEXT DEFAULT ''");
            EnsureColumn(conn, "treasury_moves", "reversal_of", "TEXT");
            EnsureColumn(conn, "supplier_payments", "purchase_id", "TEXT");
            EnsureColumn(conn, "treasury_moves", "receipt_id", "TEXT");
            EnsureColumn(conn, "items", "cost", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(conn, "items", "quick", "INTEGER NOT NULL DEFAULT 0");
            // passwords: a salt and a hash per user, and a flag for a password somebody else set
            EnsureColumn(conn, "users", "pin_hash", "TEXT DEFAULT ''");
            EnsureColumn(conn, "users", "pin_salt", "TEXT DEFAULT ''");
            EnsureColumn(conn, "users", "pin_iterations", "INTEGER NOT NULL DEFAULT 0");
            EnsureColumn(conn, "users", "must_change_pin", "INTEGER NOT NULL DEFAULT 0");

            if (Count(conn, "SELECT COUNT(*) FROM cafe_tables") == 0) SeedTables(conn);
            if (Count(conn, "SELECT COUNT(*) FROM sections") == 0) SeedSections(conn);
            NormalizeDefaultSection(conn);
            if (Count(conn, "SELECT COUNT(*) FROM items") == 0) SeedItems(conn);
            SeedSettings(conn);

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT OR REPLACE INTO meta(key, value) VALUES('schema_version', @v)";
                cmd.Parameters.AddWithValue("@v", Version.ToString());
                cmd.ExecuteNonQuery();
            }
        }

        private static void EnsureColumn(SQLiteConnection conn, string table, string column, string definition)
        {
            var exists = false;
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(" + table + ")";
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var name = Convert.ToString(reader["name"]);
                        if (string.Equals(name, column, StringComparison.OrdinalIgnoreCase))
                        {
                            exists = true;
                            break;
                        }
                    }
                }
            }

            if (exists) return;
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "ALTER TABLE " + table + " ADD COLUMN " + column + " " + definition;
                cmd.ExecuteNonQuery();
            }
        }

        private static int Count(SQLiteConnection conn, string sql)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = sql;
                var v = cmd.ExecuteScalar();
                return v == null || v == DBNull.Value ? 0 : Convert.ToInt32(v);
            }
        }

        /// <summary>
        /// The sections a shop already uses come from its tables, so an existing database keeps its
        /// layout the first time this version opens it.
        /// </summary>
        private static void SeedSections(SQLiteConnection conn)
        {
            using (var read = conn.CreateCommand())
            {
                read.CommandText = "SELECT DISTINCT section FROM cafe_tables WHERE section IS NOT NULL AND section <> '' ORDER BY section";
                var names = new System.Collections.Generic.List<string>();
                using (var r = read.ExecuteReader())
                {
                    while (r.Read()) names.Add(r.GetString(0));
                }
                var order = 0;
                foreach (var name in names)
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = "INSERT INTO sections(id, name, sort_order) VALUES(@p0, @p1, @p2)";
                        cmd.Parameters.AddWithValue("@p0", "sec_" + Guid.NewGuid().ToString("N").Substring(0, 10));
                        cmd.Parameters.AddWithValue("@p1", name);
                        cmd.Parameters.AddWithValue("@p2", order++);
                        cmd.ExecuteNonQuery();
                    }
                }
                if (names.Count == 0)
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = "INSERT INTO sections(id, name, sort_order) VALUES(@p0, @p1, 0)";
                        cmd.Parameters.AddWithValue("@p0", "sec_main");
                        cmd.Parameters.AddWithValue("@p1", "الصالة");
                        cmd.ExecuteNonQuery();
                    }
                }
            }
        }

        /// <summary>
        /// The first version of the program wrote the default section as "main". A shop reads its
        /// sections in Arabic, so the one that came from the old default is renamed once.
        /// </summary>
        private static void NormalizeDefaultSection(SQLiteConnection conn)
        {
            if (Count(conn, "SELECT COUNT(*) FROM sections WHERE name = 'main'") == 0) return;
            if (Count(conn, "SELECT COUNT(*) FROM sections WHERE name = 'الصالة'") > 0) return;
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE sections SET name = 'الصالة' WHERE name = 'main'";
                cmd.ExecuteNonQuery();
            }
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE cafe_tables SET section = 'الصالة' WHERE section = 'main'";
                cmd.ExecuteNonQuery();
            }
        }

        private static void SeedTables(SQLiteConnection conn)
        {
            var now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            for (int i = 1; i <= 20; i++)
            {
                InsertTable(conn, "table" + i.ToString(CultureInfo.InvariantCulture), "ترابيزة " + i.ToString(CultureInfo.InvariantCulture), "regular", i, now);
            }
            InsertTable(conn, "ps1", "بلايستيشن 1", "rental", 21, now);
            InsertTable(conn, "ps2", "بلايستيشن 2", "rental", 22, now);
            InsertTable(conn, "billiard1", "بلياردو", "rental", 23, now);
        }

        private static void InsertTable(SQLiteConnection conn, string id, string name, string type, int sort, string now)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"INSERT INTO cafe_tables(id, name, type, section, capacity, customer_name, sort_order, is_active, created_at, updated_at)
                                    VALUES(@id, @name, @type, 'main', 4, '', @sort, 1, @now, @now)";
                cmd.Parameters.AddWithValue("@id", id);
                cmd.Parameters.AddWithValue("@name", name);
                cmd.Parameters.AddWithValue("@type", type);
                cmd.Parameters.AddWithValue("@sort", sort);
                cmd.Parameters.AddWithValue("@now", now);
                cmd.ExecuteNonQuery();
            }
        }

        private static void SeedItems(SQLiteConnection conn)
        {
            // A starter menu for the cafe: drinks, fruit, shisha. Mohamed edits these in "الأصناف".
            string[,] data = new string[,] {
                {"شاي", "10", "مشروبات ساخنة"},
                {"شاي بالنعناع", "12", "مشروبات ساخنة"},
                {"قهوة تركي", "20", "مشروبات ساخنة"},
                {"قهوة فرنساوي", "25", "مشروبات ساخنة"},
                {"إسبريسو", "30", "مشروبات ساخنة"},
                {"نسكافيه", "25", "مشروبات ساخنة"},
                {"كابتشينو", "35", "مشروبات ساخنة"},
                {"لاتيه", "35", "مشروبات ساخنة"},
                {"سحلب", "30", "مشروبات ساخنة"},
                {"بيبسي", "15", "مشروبات باردة"},
                {"كوكاكولا", "15", "مشروبات باردة"},
                {"سبرايت", "15", "مشروبات باردة"},
                {"مياه معدنية", "7", "مشروبات باردة"},
                {"ريد بول", "45", "مشروبات باردة"},
                {"آيس كوفي", "40", "مشروبات باردة"},
                {"ميلك شيك", "40", "مشروبات باردة"},
                {"عصير برتقال", "30", "عصائر"},
                {"عصير مانجو", "35", "عصائر"},
                {"عصير فراولة", "35", "عصائر"},
                {"عصير جوافة", "30", "عصائر"},
                {"ليمون بالنعناع", "25", "عصائر"},
                {"عصير مشكل", "40", "عصائر"},
                {"فواكه مشكلة", "60", "فواكه"},
                {"طبق بطيخ", "35", "فواكه"},
                {"طبق مانجو", "45", "فواكه"},
                {"شيشة تفاحتين", "45", "شيشة"},
                {"شيشة عنب", "45", "شيشة"},
                {"شيشة معسل", "40", "شيشة"},
                {"شيشة ليمون نعناع", "50", "شيشة"},
                {"رأس زيادة", "15", "شيشة"},
                {"بطاطس شيبسي", "15", "سناكس"},
                {"ساندوتش جبنة", "25", "سناكس"},
                {"ساندوتش بسطرمة", "35", "سناكس"},
                {"مكسرات", "40", "سناكس"}
            };

            var now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            for (int i = 0; i < data.GetLength(0); i++)
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT INTO items(id, name, price, category, sort_order, is_active, created_at, updated_at)
                                        VALUES(@id, @name, @price, @cat, @sort, 1, @now, @now)";
                    cmd.Parameters.AddWithValue("@id", "itm_" + (i + 1).ToString("000"));
                    cmd.Parameters.AddWithValue("@name", data[i, 0]);
                    cmd.Parameters.AddWithValue("@price", double.Parse(data[i, 1], System.Globalization.CultureInfo.InvariantCulture));
                    cmd.Parameters.AddWithValue("@cat", data[i, 2]);
                    cmd.Parameters.AddWithValue("@sort", i + 1);
                    cmd.Parameters.AddWithValue("@now", now);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        private static void SeedSettings(SQLiteConnection conn)
        {
            string[,] defaults = new string[,] {
                {"cafe_name", "كافيه العميد"},
                {"currency", "ج.م"},
                {"printer_name", ""},
                {"receipt_footer", "شكراً لزيارتكم - نتشرف بخدمتكم"},
                {"rental_price_30min", "15"},
                {"rental_price_60min", "30"},
                {"rental_price_open_half_hour", "15"},
                {"auto_backup_enabled", "1"},
                {"business_day_start_hour", "7"},
                {"business_day_end_hour", "6"},
                {"last_backup_date", ""},
                {"theme", "light"},
                {"allow_negative_stock", "0"},
                {"last_update_check", ""},
                {"server_enabled", "0"},
                {"server_port", "8787"},
                {"server_token", ""},
                {"max_discount_percent", "20"}
            };

            for (int i = 0; i < defaults.GetLength(0); i++)
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "INSERT OR IGNORE INTO settings(key, value) VALUES(@k, @v)";
                    cmd.Parameters.AddWithValue("@k", defaults[i, 0]);
                    cmd.Parameters.AddWithValue("@v", defaults[i, 1]);
                    cmd.ExecuteNonQuery();
                }
            }
        }
    }
}
