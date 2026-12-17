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
    public void SqlServer_guards_the_timeouts_table_name_length_before_it_looks_the_table_up()
    {
        var saga = new SagaDefinition(tableSuffix: new string('A', 120), name: "LongSaga");

        var createScript = SagaScriptBuilder.BuildCreateScript(saga, BuildSqlDialect.MsSqlServer);
        var dropScript = SagaScriptBuilder.BuildDropScript(saga, BuildSqlDialect.MsSqlServer);

        SqlValidator.Validate(createScript);
        SqlValidator.Validate(dropScript);
        const string guard = "if datalength(@timeoutsTableNameWithoutSchema) / 2 <= 128";
        Assert.Multiple(() =>
        {
            Assert.That(createScript, Does.Contain(guard));
            Assert.That(createScript.IndexOf(guard), Is.LessThan(createScript.IndexOf("object_id(@timeoutsTableName)")));
            Assert.That(dropScript, Does.Contain(guard));
            Assert.That(dropScript.IndexOf(guard), Is.LessThan(dropScript.IndexOf("object_id(@timeoutsTableName)")));
            Assert.That(dropScript.IndexOf("object_id(@tableName)"), Is.GreaterThan(dropScript.IndexOf("object_id(@timeoutsTableName)")));
        });
    }

    [Test]
    public void Oracle_shortens_a_timeouts_table_name_that_exceeds_30_characters_with_a_hash()
    {
        var saga = new SagaDefinition(tableSuffix: new string('A', 27), name: "LongSaga");

        var script = SagaScriptBuilder.BuildCreateScript(saga, BuildSqlDialect.Oracle);

        Assert.That(script, Does.Match("create table \"AAAAAAAAAAAAAAAAAA_T[0-9A-F]{8}\""));
    }

    [Test]
    public void Oracle_uses_the_plain_timeouts_table_name_when_it_fits_30_characters()
    {
        var saga = new SagaDefinition(tableSuffix: new string('A', 21), name: "LongSaga");

        var script = SagaScriptBuilder.BuildCreateScript(saga, BuildSqlDialect.Oracle);

        Assert.That(script, Does.Contain("create table \"AAAAAAAAAAAAAAAAAAAAA_TIMEOUTS\""));
    }
}