using System.Text.RegularExpressions;

namespace Acheve.AppHost.Tests
{
    // OncallGrafana rewrites the checked-in dashboards and alert rules by exact text. These tests run it on them, so a
    // change to an original that a rule no longer matches fails here and not at the next AppHost start.
    public sealed class OncallGrafanaTests : IDisposable
    {
        private static readonly string Originals =
            Path.Combine(RepositoryRoot(), "src", "Aspire", "Acheve.AppHost", "grafana");

        private readonly string _temp = Directory.CreateTempSubdirectory("oncall-grafana-").FullName;

        public void Dispose() => Directory.Delete(_temp, recursive: true);

        [Fact]
        public void Copies_every_dashboard_but_chaos_run()
        {
            var (dashboards, _) = OncallGrafana.Prepare(Originals, _temp);

            var expected = FileNames(Path.Combine(Originals, "dashboards")).Where(x => x != "chaos-run.json");
            FileNames(dashboards).ShouldBe(expected);
        }

        // A failed scrape still reports under the job's name, so only up == 0 says that Keycloak or RabbitMQ is down.
        [Fact]
        public void Service_down_catches_a_failed_scrape_in_both_Grafanas()
        {
            var (_, oncall) = OncallGrafana.Prepare(Originals, _temp);

            foreach (var path in new[] { Path.Combine(Originals, "provisioning", "alerting.yaml"), oncall })
            {
                File.ReadAllText(path).ShouldContain("up{job=~\"rabbitmq.*|keycloak\"} == 0");
            }
        }

        [Fact]
        public void Leaves_no_half_rewritten_template_in_the_alert_rules()
        {
            var (_, alerting) = OncallGrafana.Prepare(Originals, _temp);

            var text = File.ReadAllText(alerting);
            Regex.Count(text, @"\{\{ end \}\}").ShouldBe(Regex.Count(text, @"\{\{ (if|range|with) "));
        }

        [Fact]
        public void Fails_when_an_original_mentions_chaos_in_a_way_no_rule_covers()
        {
            var changed = Path.Combine(_temp, "originals");
            Directory.CreateDirectory(Path.Combine(changed, "dashboards"));
            Directory.CreateDirectory(Path.Combine(changed, "provisioning"));
            File.WriteAllText(Path.Combine(changed, "provisioning", "alerting.yaml"), "summary: chaos is running\n");

            var error = Should.Throw<InvalidOperationException>(
                () => OncallGrafana.Prepare(changed, Path.Combine(_temp, "output")));

            error.Message.ShouldContain("summary: chaos is running");
        }

        private static IEnumerable<string> FileNames(string directory) =>
            Directory.EnumerateFiles(directory, "*.json").Select(x => Path.GetFileName(x)).Order(StringComparer.Ordinal);

        internal static string RepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);

            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Estimations.slnx")))
            {
                directory = directory.Parent;
            }

            return directory?.FullName ?? throw new InvalidOperationException("Estimations.slnx not found.");
        }
    }
}
