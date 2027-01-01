namespace TokenPanel.Tests;

/// The same texts as in the Mac version's Tests/main.swift.
static class Fixtures
{
    public const string Graph = """
        {"contributions":[
         {"date":"2026-12-29","clients":[
          {"client":"claude","modelId":"opus","tokens":{"input":1,"output":2,"cacheRead":100,"cacheWrite":10,"reasoning":0},"cost":1.5,"messages":3,"costProvenance":{"kind":"estimated"}},
          {"client":"antigravity-cli","modelId":"g1","tokens":{"input":5,"output":5,"cacheRead":0,"cacheWrite":0,"reasoning":1},"cost":0,"messages":1,"costProvenance":{"kind":"unknown"}},
          {"client":"antigravity-extension","modelId":"g2","tokens":{"input":7,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0},"cost":0.5,"messages":1}]},
         {"date":"2026-12-30","clients":[
          {"client":"brand-new-tool","modelId":"x","tokens":{"input":9,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0},"cost":0,"messages":1}]},
         {"date":"2026-08-03","clients":[
          {"client":"codex","modelId":"gpt","tokens":{"input":1000,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0},"cost":2,"messages":4}]}]}
        """;
    public const string Hours = """
        {"entries":[{"hour":"2026-12-29 00:00","input":50,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"messageCount":1,"cost":0.1},{"hour":"2026-12-29 01:00","input":60,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"messageCount":1,"cost":0.1},{"hour":"2026-12-30 00:00","input":9,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"messageCount":1,"cost":0}]}
        """;
    public const string CodexLine = """
        {"timestamp":"2026-12-29T16:52:11.168Z","payload":{"rate_limits":{"limit_id":"codex","primary":{"used_percent":72.0,"window_minutes":300,"resets_at":1798580341},"secondary":{"used_percent":43.0,"window_minutes":10080,"resets_at":1799128936},"plan_type":"plus"}}}
        """;
    public const string ClaudeStart = """
        {"type":"control_response","response":{"subtype":"success","request_id":"start","response":{"account":{"subscriptionType":"Claude Pro","apiProvider":"firstParty"}}}}
        """;
    public const string ClaudeUsage = """
        {"type":"control_response","response":{"subtype":"success","request_id":"usage","response":{"rate_limits_available":true,"rate_limits":{"five_hour":{"utilization":53,"resets_at":"2026-12-29T19:40:00+00:00"},"seven_day":{"utilization":65,"resets_at":"2026-12-31T22:00:00.420040+00:00"},"seven_day_opus":null,"limits":[{"group":"weekly","percent":65,"scope":null},{"group":"weekly","percent":12,"resets_at":"2026-12-31T22:00:00+00:00","scope":{"model":{"display_name":"Opus"}}}]}}}}
        """;
    public const string Antigravity = """
        {"status":"SUCCESS","command":{"name":"usage","data":{"groups":[{"name":"Gemini Models","buckets":[{"window":"weekly","remaining_fraction":0.94,"reset_time":"2027-01-04T12:00:00Z"},{"window":"5h","remaining_fraction":0.75}]},{"name":"Claude and GPT models","buckets":[{"window":"weekly","remaining_fraction":1}]}]}}}
        """;
    public const string CodexLive = """
        {"id":2,"result":{"rateLimits":{"primary":{"usedPercent":100,"windowDurationMins":300,"resetsAt":1798580341},"secondary":null,"planType":"plus"}}}
        """;
    public const string CopilotNote = """
        {"jsonrpc":"2.0","method":"note","params":{"text":"你好"}}
        """;
    public const string CopilotQuota = """
        {"jsonrpc":"2.0","id":1,"result":{"quotaSnapshots":{"chat":{"entitlementRequests":200,"usedRequests":90,"remainingPercentage":55,"resetDate":"2027-01-01T00:00:00.000Z"},"premium_interactions":{"hasQuota":false,"entitlementRequests":0,"usedRequests":0}}}}
        """;
    public const string CopilotUsedUp = """
        {"id":1,"result":{"quotaSnapshots":{"chat":{"entitlementRequests":200,"usedRequests":200,"remainingPercentage":0,"hasQuota":false}}}}
        """;
    public const string ZCodeLine = """
        [2026-12-28 22:48:36.013] [info] [usage-stats] billing/balance 请求完成 {"payload":{"data":{"server_time":1798469316,"plans":[{"name":"ZCode Start Plan"}],"balances":[{"show_name":"GLM-5.4","total_units":3000000,"remaining_units":3000000,"period_end":1798473599},{"show_name":"GLM-5.3-Flash","total_units":5000000,"remaining_units":1000000,"period_start":1798387200,"period_end":1798473599}]}}}
        """;
    public const string WorkBuddy = """
        {"code":0,"data":{"SubscriptionPackageName":"Free","Packages":[{"CycleTotalCapacity":"100","CycleRemainCapacity":"40"},{"CycleTotalCapacity":300,"CycleRemainCapacity":60}]}}
        """;
}
