using System.Text.RegularExpressions;
using NServiceBus;
using NUnit.Framework;
using Particular.Approvals;

public abstract class SagaCommandTests
{
    SqlDialect sqlDialect;

    public SagaCommandTests(SqlDialect sqlDialect)
    {
        this.sqlDialect = sqlDialect;
    }

    [Test]
    public void Complete()
    {
        Approver.Verify(sqlDialect.BuildCompleteCommand("TheTableName"), scenario: GetType().Name);
    }

    [Test]
    public void GetByProperty()
    {
        Approver.Verify(sqlDialect.BuildGetByPropertyCommand("ThePropertyName", "TheTableName"), scenario: GetType().Name);
    }

    [Test]
    public void GetBySagaId()
    {
        Approver.Verify(sqlDialect.BuildGetBySagaIdCommand("TheTableName"), scenario: GetType().Name);
    }

    [Test]
    public void Save()
    {
        Approver.Verify(sqlDialect.BuildSaveCommand("CorrelationName", "TransitionalName", "TheTableName"), scenario: GetType().Name);
    }

    [Test]
    public void SelectFrom()
    {
        Approver.Verify(sqlDialect.BuildSelectFromCommand("TheTableName")("1 = 1"), scenario: GetType().Name);
    }

    [Test]
    public void Update()
    {
        Approver.Verify(sqlDialect.BuildUpdateCommand("TransitionalName", "TheTableName"), scenario: GetType().Name);
    }

    [Test]
    public void UpdateWithMetadata()
    {
        Approver.Verify(sqlDialect.BuildUpdateWithMetadataCommand("TransitionalName", "TheTableName"), scenario: GetType().Name);
    }

    [Test]
    public void InitialConcurrencyMatchesSave()
    {
        var saveCommand = sqlDialect.BuildSaveCommand("CorrelationName", "TransitionalName", "TheTableName");

        var literals = Regex.Matches(saveCommand, @"^\s+(\d+),?\r?$", RegexOptions.Multiline);

        Assert.That(literals, Has.Count.EqualTo(1));
        Assert.That(int.Parse(literals[0].Groups[1].Value), Is.EqualTo(SqlDialect.InitialConcurrency));
    }

    [TestFixture]
    public class MsSql : SagaCommandTests
    {
        public MsSql() :
            base(new SqlDialect.MsSqlServer
            {
                Schema = "TheSchema"
            })
        {
        }
    }

    [TestFixture]
    public class Oracle : SagaCommandTests
    {
        public Oracle() :
            base(new SqlDialect.Oracle())
        {
        }
    }

    [TestFixture]
    public class MySql : SagaCommandTests
    {
        public MySql() :
            base(new SqlDialect.MySql())
        {
        }
    }

    [TestFixture]
    public class PostgreSql : SagaCommandTests
    {
        public PostgreSql() :
            base(new SqlDialect.PostgreSql())
        {
        }
    }
}