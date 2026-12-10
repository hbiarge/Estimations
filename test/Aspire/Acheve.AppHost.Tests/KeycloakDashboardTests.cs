using System.Text.Json.Nodes;

namespace Acheve.AppHost.Tests
{
    // The queries of the Keycloak dashboard that are easy to get wrong without noticing.
    public sealed class KeycloakDashboardTests
    {
        [Theory]
        [InlineData("Logins by customer", "error=\"\"")]
        [InlineData("Failed logins by customer and error", "error!=\"\"")]
        public void Login_panels_count_customers_only_and_survive_new_and_reset_counters(string panel, string errorFilter)
        {
            var query = Query(panel);

            query.ShouldContain("realm=\"estimations\"");
            query.ShouldContain("event=\"client_login\"");
            query.ShouldContain(errorFilter);
            query.ShouldContain("* 0)");        // a series that didn't exist a minute ago counts from zero
            query.ShouldContain("clamp_min(");  // a restart resets the counters
        }

        [Fact]
        public void Traces_panel_lists_only_token_requests() =>
            Query("Recent Keycloak traces").ShouldContain("span.http.route = \"/realms/{realm}/protocol/{protocol}/token\"");

        // The query of the first target of the panel with that title.
        private static string Query(string title)
        {
            var path = Path.Combine(
                OncallGrafanaTests.RepositoryRoot(), "src", "Aspire", "Acheve.AppHost", "grafana", "dashboards", "keycloak.json");
            var panel = JsonNode.Parse(File.ReadAllText(path))!["panels"]!.AsArray()
                .Single(x => x!["title"]!.GetValue<string>() == title && x["targets"] is not null)!;
            var target = panel["targets"]![0]!;

            return (target["expr"] ?? target["query"])!.GetValue<string>();
        }
    }
}
