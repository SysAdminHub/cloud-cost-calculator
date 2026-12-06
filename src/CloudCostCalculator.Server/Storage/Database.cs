using CloudCostCalculator.Shared;
using Microsoft.Data.Sqlite;

namespace CloudCostCalculator.Server.Storage;

/// <summary>
/// Thin data access layer on top of SQLite. Money is stored as integer cents.
/// Only anonymous data is stored: no IP addresses, user agents or other personal data.
/// </summary>
public sealed class Database(string filePath)
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = filePath,
        ForeignKeys = true,
        Pooling = true,
    }.ToString();

    public string FilePath { get; } = filePath;

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    public void Initialize()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;

            CREATE TABLE IF NOT EXISTS submissions (
                id                  INTEGER PRIMARY KEY AUTOINCREMENT,
                created_on          TEXT    NOT NULL,   -- date only (yyyy-MM-dd, UTC)
                currency            TEXT    NOT NULL DEFAULT 'EUR',  -- EUR | USD
                monthly_total_cents INTEGER NOT NULL,
                yearly_total_cents  INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS submission_items (
                submission_id INTEGER NOT NULL REFERENCES submissions(id) ON DELETE CASCADE,
                service_id    TEXT    NOT NULL,
                price_cents   INTEGER NOT NULL,         -- price per billing cycle
                billing       TEXT    NOT NULL,         -- Monthly | Yearly
                monthly_cents INTEGER NOT NULL,         -- normalized to one month
                PRIMARY KEY (submission_id, service_id)
            );

            CREATE INDEX IF NOT EXISTS ix_items_service ON submission_items(service_id);

            -- Usage log: one counter per day, event kind and target (page or service id). Nothing else.
            CREATE TABLE IF NOT EXISTS usage_counts (
                day    TEXT    NOT NULL,               -- yyyy-MM-dd, UTC
                kind   TEXT    NOT NULL,               -- PageView | ServiceSelected | ServiceDeselected
                target TEXT    NOT NULL,               -- page key or service id
                count  INTEGER NOT NULL,
                PRIMARY KEY (day, kind, target)
            );

            -- Feedback from the calculator: short structured fields only, no contact data.
            CREATE TABLE IF NOT EXISTS feedback (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                created_on    TEXT    NOT NULL,         -- date only (yyyy-MM-dd, UTC)
                kind          TEXT    NOT NULL,         -- SuggestService | WrongPrice
                service_name  TEXT,                     -- SuggestService: the missing service
                alternative   TEXT,                     -- SuggestService: optional self-hosted alternative
                service_id    TEXT,                     -- WrongPrice: catalog id
                currency      TEXT    NOT NULL DEFAULT 'EUR',
                price_cents   INTEGER                   -- WrongPrice: optional current price
            );
            """;
        cmd.ExecuteNonQuery();

        AddCurrencyColumn(db);
        MigrateOldVisitCounter(db);
    }

    /// <summary>Databases from before the EUR/USD switch have no currency column; their submissions were all in EUR.</summary>
    private static void AddCurrencyColumn(SqliteConnection db)
    {
        using var check = db.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM pragma_table_info('submissions') WHERE name = 'currency'";
        if (Convert.ToInt32(check.ExecuteScalar()) > 0) return;

        using var alter = db.CreateCommand();
        alter.CommandText = "ALTER TABLE submissions ADD COLUMN currency TEXT NOT NULL DEFAULT 'EUR'";
        alter.ExecuteNonQuery();
    }

    /// <summary>Earlier versions had a plain "visits" table (page views per day). Its numbers move into usage_counts once.</summary>
    private static void MigrateOldVisitCounter(SqliteConnection db)
    {
        using var check = db.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'visits'";
        if (Convert.ToInt32(check.ExecuteScalar()) == 0) return;

        using var tx = db.BeginTransaction();
        using var migrate = db.CreateCommand();
        migrate.Transaction = tx;
        migrate.CommandText = $"""
            INSERT OR IGNORE INTO usage_counts (day, kind, target, count)
            SELECT day, '{UsageEventKind.PageView}', '{TrackedPages.Other}', count FROM visits;
            DROP TABLE visits;
            """;
        migrate.ExecuteNonQuery();
        tx.Commit();
    }

    public bool Ping()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT 1";
        return Convert.ToInt32(cmd.ExecuteScalar()) == 1;
    }

    // ---------- Submissions ----------

    public long AddSubmission(IReadOnlyList<SubmissionItemDto> items, Currency currency, decimal monthlyTotal, decimal yearlyTotal)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();

        using var insert = db.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO submissions (created_on, currency, monthly_total_cents, yearly_total_cents)
            VALUES ($day, $currency, $monthly, $yearly);
            SELECT last_insert_rowid();
            """;
        insert.Parameters.AddWithValue("$day", Today());
        insert.Parameters.AddWithValue("$currency", currency.ToString());
        insert.Parameters.AddWithValue("$monthly", ToCents(monthlyTotal));
        insert.Parameters.AddWithValue("$yearly", ToCents(yearlyTotal));
        var id = (long)insert.ExecuteScalar()!;

        using var item = db.CreateCommand();
        item.Transaction = tx;
        item.CommandText = """
            INSERT INTO submission_items (submission_id, service_id, price_cents, billing, monthly_cents)
            VALUES ($id, $service, $price, $billing, $monthly);
            """;
        var pId = item.Parameters.Add("$id", SqliteType.Integer);
        var pService = item.Parameters.Add("$service", SqliteType.Text);
        var pPrice = item.Parameters.Add("$price", SqliteType.Integer);
        var pBilling = item.Parameters.Add("$billing", SqliteType.Text);
        var pMonthly = item.Parameters.Add("$monthly", SqliteType.Integer);

        foreach (var i in items)
        {
            pId.Value = id;
            pService.Value = i.ServiceId;
            pPrice.Value = ToCents(i.Price);
            pBilling.Value = i.Billing.ToString();
            pMonthly.Value = ToCents(Pricing.ToMonthly(i.Price, i.Billing));
            item.ExecuteNonQuery();
        }

        tx.Commit();
        return id;
    }

    public List<AdminSubmissionDto> ListSubmissions(int limit)
    {
        using var db = Open();
        var result = new List<AdminSubmissionDto>();
        var byId = new Dictionary<long, AdminSubmissionDto>();

        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = """
                SELECT id, created_on, currency, monthly_total_cents, yearly_total_cents
                FROM submissions ORDER BY id DESC LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", limit);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var dto = new AdminSubmissionDto(r.GetInt64(0), r.GetString(1), ParseCurrency(r.GetString(2)),
                    FromCents(r.GetInt64(3)), FromCents(r.GetInt64(4)), []);
                result.Add(dto);
                byId[dto.Id] = dto;
            }
        }

        if (result.Count == 0) return result;

        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = """
                SELECT submission_id, service_id, price_cents, billing
                FROM submission_items WHERE submission_id >= $minId ORDER BY service_id;
                """;
            cmd.Parameters.AddWithValue("$minId", result[^1].Id);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (!byId.TryGetValue(r.GetInt64(0), out var dto)) continue;
                var billing = Enum.TryParse<BillingCycle>(r.GetString(3), out var b) ? b : BillingCycle.Monthly;
                dto.Items.Add(new SubmissionItemDto(r.GetString(1), FromCents(r.GetInt64(2)), billing));
            }
        }

        return result;
    }

    public bool DeleteSubmission(long id)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM submissions WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    // ---------- Stats ----------

    public StatsDto GetStats(int top)
    {
        using var db = Open();

        // Averages are calculated per currency - EUR and USD are never mixed.
        var byCurrency = new List<CurrencyStats>();
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = """
                SELECT currency, COUNT(*), AVG(yearly_total_cents)
                FROM submissions GROUP BY currency ORDER BY currency;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
                byCurrency.Add(new CurrencyStats(ParseCurrency(r.GetString(0)), r.GetInt32(1), Math.Round((decimal)r.GetDouble(2) / 100m, 2)));
        }

        // Counting services works across currencies; the money spent is summed per currency.
        var rows = new List<(string ServiceId, Currency Currency, int Count, long MonthlyCents)>();
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = """
                SELECT i.service_id, s.currency, COUNT(*), SUM(i.monthly_cents)
                FROM submission_items i JOIN submissions s ON s.id = i.submission_id
                GROUP BY i.service_id, s.currency;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read()) rows.Add((r.GetString(0), ParseCurrency(r.GetString(1)), r.GetInt32(2), r.GetInt64(3)));
        }

        // Own entries ("custom") count towards the totals above, but they are not a service of their own.
        var services = rows
            .Where(x => x.ServiceId != SubscriptionCatalog.CustomId)
            .GroupBy(x => x.ServiceId)
            .Select(g => (ServiceId: g.Key, Count: g.Sum(x => x.Count),
                          Spend: g.OrderBy(x => x.Currency).Select(x => new Amount(x.Currency, FromCents(x.MonthlyCents * 12))).ToList()))
            .OrderByDescending(x => x.Count).ThenBy(x => x.ServiceId, StringComparer.Ordinal)
            .ToList();

        var mostCommon = services
            .Take(top)
            .Select(s => new ServiceCount(s.ServiceId, SubscriptionCatalog.Find(s.ServiceId)?.Name ?? s.ServiceId, s.Count))
            .ToList();

        // "Could be replaced most often": the service with a self-hosted alternative that appears in the most submissions.
        ReplaceableService? replaceable = services
            .Select(s => (s, info: SubscriptionCatalog.Find(s.ServiceId)))
            .Where(x => x.info?.Alternative is not null)
            .Select(x => new ReplaceableService(x.s.ServiceId, x.info!.Name, x.info.Alternative!.Name, x.s.Count, x.s.Spend))
            .FirstOrDefault();

        return new StatsDto(byCurrency.Sum(c => c.Submissions), byCurrency, mostCommon, replaceable);
    }

    // ---------- Usage log ----------

    public void CountEvent(UsageEventKind kind, string target)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO usage_counts (day, kind, target, count) VALUES ($day, $kind, $target, 1)
            ON CONFLICT(day, kind, target) DO UPDATE SET count = count + 1;
            """;
        cmd.Parameters.AddWithValue("$day", Today());
        cmd.Parameters.AddWithValue("$kind", kind.ToString());
        cmd.Parameters.AddWithValue("$target", target);
        cmd.ExecuteNonQuery();
    }

    /// <summary>All counters of the last <paramref name="days"/> days (today included).</summary>
    public List<UsageCount> ListUsage(int days)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT day, kind, target, count FROM usage_counts
            WHERE day >= $from ORDER BY day DESC, kind, target;
            """;
        cmd.Parameters.AddWithValue("$from", DateTime.UtcNow.AddDays(-(days - 1)).ToString("yyyy-MM-dd"));
        using var r = cmd.ExecuteReader();
        var result = new List<UsageCount>();
        while (r.Read())
        {
            if (!Enum.TryParse<UsageEventKind>(r.GetString(1), out var kind)) continue;
            result.Add(new UsageCount(r.GetString(0), kind, r.GetString(2), r.GetInt32(3)));
        }
        return result;
    }

    // ---------- Feedback ----------

    public void AddFeedback(FeedbackRequest f)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO feedback (created_on, kind, service_name, alternative, service_id, currency, price_cents)
            VALUES ($day, $kind, $name, $alternative, $service, $currency, $price);
            """;
        cmd.Parameters.AddWithValue("$day", Today());
        cmd.Parameters.AddWithValue("$kind", f.Kind.ToString());
        cmd.Parameters.AddWithValue("$name", (object?)f.ServiceName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$alternative", (object?)f.Alternative ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$service", (object?)f.ServiceId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$currency", f.Currency.ToString());
        cmd.Parameters.AddWithValue("$price", f.CurrentPrice is { } p ? ToCents(p) : DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public List<AdminFeedbackDto> ListFeedback(int limit)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT id, created_on, kind, service_name, alternative, service_id, currency, price_cents
            FROM feedback ORDER BY id DESC LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);
        using var r = cmd.ExecuteReader();
        var result = new List<AdminFeedbackDto>();
        while (r.Read())
        {
            if (!Enum.TryParse<FeedbackKind>(r.GetString(2), out var kind)) continue;
            result.Add(new AdminFeedbackDto(r.GetInt64(0), r.GetString(1), kind,
                r.IsDBNull(3) ? null : r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5),
                ParseCurrency(r.GetString(6)),
                r.IsDBNull(7) ? null : FromCents(r.GetInt64(7))));
        }
        return result;
    }

    public bool DeleteFeedback(long id)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM feedback WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    // ---------- Helpers ----------

    private static Currency ParseCurrency(string value) =>
        Enum.TryParse<Currency>(value, out var c) ? c : Currency.EUR;

    private static string Today() => DateTime.UtcNow.ToString("yyyy-MM-dd");

    private static long ToCents(decimal value) => (long)Math.Round(value * 100m, MidpointRounding.AwayFromZero);

    private static decimal FromCents(long cents) => cents / 100m;
}
