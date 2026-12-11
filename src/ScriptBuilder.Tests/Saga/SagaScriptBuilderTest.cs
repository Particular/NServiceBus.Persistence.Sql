using System.IO;
using System.Text;
using NServiceBus.Persistence.Sql.ScriptBuilder;
using NUnit.Framework;
using Particular.Approvals;

[TestFixture]
public class SagaScriptBuilderTest
{
    [Test]
    [TestCase(BuildSqlDialect.MsSqlServer)]
    [TestCase(BuildSqlDialect.MySql)]
    [TestCase(BuildSqlDialect.Oracle)]
    [TestCase(BuildSqlDialect.PostgreSql)]
    public void CreateWithCorrelation(BuildSqlDialect sqlDialect)
    {
        var saga = new SagaDefinition(
            name: "theSaga",
            tableSuffix: "theSaga",
            correlationProperty: new CorrelationProperty
            (
                name: "CorrelationProperty",
                type: CorrelationPropertyType.String
            )
        );

        var builder = new StringBuilder();
        using (var writer = new StringWriter(builder))
        {
            SagaScriptBuilder.BuildCreateScript(saga, sqlDialect, writer);
        }
        var script = builder.ToString();

        if (sqlDialect == BuildSqlDialect.MsSqlServer)
        {
            SqlValidator.Validate(script);
        }

        Assert.That(script, Is.EqualTo(script.ReplaceLineEndings()), "Line endings are not consistent");

        Approver.Verify(script, scenario: "ForScenario." + sqlDialect);
    }

    [Test]
    [TestCase(BuildSqlDialect.MsSqlServer)]
    [TestCase(BuildSqlDialect.MySql)]
    [TestCase(BuildSqlDialect.Oracle)]
    [TestCase(BuildSqlDialect.PostgreSql)]
    public void CreateWithCorrelationAndTransitional(BuildSqlDialect sqlDialect)
    {
        var saga = new SagaDefinition(
            tableSuffix: "theSaga",
            name: "theSaga",
            correlationProperty: new CorrelationProperty
            (
                name: "CorrelationProperty",
                type: CorrelationPropertyType.String
            ),
            transitionalCorrelationProperty: new CorrelationProperty
            (
                name: "TransitionalProperty",
                type: CorrelationPropertyType.String
            )
        );

        var builder = new StringBuilder();
        using (var writer = new StringWriter(builder))
        {
            SagaScriptBuilder.BuildCreateScript(saga, sqlDialect, writer);
        }
        var script = builder.ToString();

        if (sqlDialect == BuildSqlDialect.MsSqlServer)
        {
            SqlValidator.Validate(script);
        }

        Assert.That(script, Is.EqualTo(script.ReplaceLineEndings()), "Line endings are not consistent");

        Approver.Verify(script, scenario: "ForScenario." + sqlDialect);
    }

    [Test]
    [TestCase(BuildSqlDialect.MsSqlServer)]
    [TestCase(BuildSqlDialect.MySql)]
    [TestCase(BuildSqlDialect.Oracle)]
    [TestCase(BuildSqlDialect.PostgreSql)]
    public void BuildDropScript(BuildSqlDialect sqlDialect)
    {
        var builder = new StringBuilder();
        using (var writer = new StringWriter(builder))
        {
            var saga = new SagaDefinition(
                correlationProperty: new CorrelationProperty
                (
                    name: "CorrelationProperty",
                    type: CorrelationPropertyType.String
                ),
                tableSuffix: "theSaga",
                name: "theSaga"
            );
            SagaScriptBuilder.BuildDropScript(saga, sqlDialect, writer);
        }
        var script = builder.ToString();
        if (sqlDialect == BuildSqlDialect.MsSqlServer)
        {
            SqlValidator.Validate(script);
        }

        Assert.That(script, Is.EqualTo(script.ReplaceLineEndings()), "Line endings are not consistent");

        Approver.Verify(script, scenario: "ForScenario." + sqlDialect);
    }

    [Test]
    [TestCase(BuildSqlDialect.MsSqlServer)]
    [TestCase(BuildSqlDialect.MySql)]
    [TestCase(BuildSqlDialect.Oracle)]
    [TestCase(BuildSqlDialect.PostgreSql)]
    public void Create_script_adds_guarded_timeouts_table_that_cascades_from_the_saga_table(BuildSqlDialect sqlDialect)
    {
        var saga = new SagaDefinition(tableSuffix: "theSaga", name: "theSaga");

        var script = SagaScriptBuilder.BuildCreateScript(saga, sqlDialect);

        Assert.Multiple(() =>
        {
            Assert.That(script, Does.Contain("_Timeouts").IgnoreCase);
            Assert.That(script, Does.Contain("on delete cascade"));
            Assert.That(script, Does.Contain(sqlDialect == BuildSqlDialect.Oracle ? "if(n = 0)" : "exists").IgnoreCase);
        });
    }

    [Test]
    [TestCase(BuildSqlDialect.MsSqlServer)]
    [TestCase(BuildSqlDialect.MySql)]
    [TestCase(BuildSqlDialect.Oracle)]
    [TestCase(BuildSqlDialect.PostgreSql)]
    public void Drop_script_drops_the_timeouts_table_before_the_saga_table(BuildSqlDialect sqlDialect)
    {
        var saga = new SagaDefinition(tableSuffix: "theSaga", name: "theSaga");

        var script = SagaScriptBuilder.BuildDropScript(saga, sqlDialect);

        var timeoutsDrop = script.IndexOf("_Timeouts", System.StringComparison.OrdinalIgnoreCase);
        Assert.That(timeoutsDrop, Is.GreaterThanOrEqualTo(0));
        var sagaDrop = script.LastIndexOf("drop table", System.StringComparison.OrdinalIgnoreCase);
        Assert.That(sagaDrop, Is.GreaterThan(timeoutsDrop));
    }

    [Test]
    public void Oracle_skips_the_timeouts_table_when_its_name_exceeds_30_characters()
    {
        var saga = new SagaDefinition(tableSuffix: new string('A', 22), name: "LongSaga");

        var script = SagaScriptBuilder.BuildCreateScript(saga, BuildSqlDialect.Oracle);

        Assert.Multiple(() =>
        {
            Assert.That(script, Does.Contain("no timeouts table is created"));
            Assert.That(script, Does.Not.Contain("create table \"AAAAAAAAAAAAAAAAAAAAAA_TIMEOUTS\""));
        });
    }

    [Test]
    public void Oracle_creates_the_timeouts_table_when_its_name_fits_30_characters()
    {
        var saga = new SagaDefinition(tableSuffix: new string('A', 21), name: "LongSaga");

        var script = SagaScriptBuilder.BuildCreateScript(saga, BuildSqlDialect.Oracle);

        Assert.That(script, Does.Contain("create table \"AAAAAAAAAAAAAAAAAAAAA_TIMEOUTS\""));
    }
}