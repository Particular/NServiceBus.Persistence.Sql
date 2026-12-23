using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NServiceBus.Persistence.Sql;
using NUnit.Framework;

// Saga data stored with System.Text.Json and the package defaults, read by Newtonsoft.Json with the settings of released versions, as after a rollback.
[TestFixture]
public class SystemTextJsonRollbackSubsetTests
{
    static string Store<TSagaData>(TSagaData sagaData, JsonSerializerOptions options = null) where TSagaData : NServiceBus.IContainSagaData =>
        new SystemTextJsonSagaDataSerializer(typeof(TSagaData), options ?? SagaJsonOptions.CreateDefault()).Serialize(sagaData);

    static TSagaData ReadWithReleasedNewtonsoftJson<TSagaData>(string json) =>
        ReleasedNewtonsoftSerializer.Deserialize<TSagaData>(new StringReader(json));

    [Test]
    public void SubsetIsReadByReleasedNewtonsoftJson()
    {
        var sagaData = SystemTextJsonSagaDataSerializerTests.CreateRepresentative();

        var result = ReadWithReleasedNewtonsoftJson<RepresentativeSagaData>(Store(sagaData));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Text, Is.EqualTo(sagaData.Text));
            Assert.That(result.Number, Is.EqualTo(42));
            Assert.That(result.BigNumber, Is.EqualTo(long.MaxValue));
            Assert.That(result.Flag, Is.True);
            Assert.That(result.Status, Is.EqualTo(ShapeStatus.Done));
            Assert.That(result.StatusWithNewtonsoftStringEnumConverter, Is.EqualTo(ShapeStatus.Started));
            Assert.That(result.Reference, Is.EqualTo(sagaData.Reference));
            Assert.That(result.At, Is.EqualTo(sagaData.At));
            Assert.That(result.At.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(result.AtOffset, Is.EqualTo(sagaData.AtOffset));
            Assert.That(result.AtOffset.Offset, Is.EqualTo(TimeSpan.FromHours(2)));
            Assert.That(result.Time, Is.EqualTo(sagaData.Time));
            Assert.That(result.Date, Is.EqualTo(sagaData.Date));
            Assert.That(result.Amount, Is.EqualTo(sagaData.Amount));
            Assert.That(result.Ratio, Is.EqualTo(0.1));
            Assert.That(result.NotANumber, Is.NaN);
            Assert.That(result.PositiveInfinity, Is.EqualTo(double.PositiveInfinity));
            Assert.That(result.NegativeInfinity, Is.EqualTo(float.NegativeInfinity));
            Assert.That(result.Bytes, Is.EqualTo(sagaData.Bytes));
            Assert.That(result.Memory.ToArray(), Is.EqualTo(sagaData.Memory.ToArray()));
            Assert.That(result.Nested.Product, Is.EqualTo("nested"));
            Assert.That(result.Lines, Has.Count.EqualTo(2));
            Assert.That(result.Lines[1].Quantity, Is.EqualTo(3));
            Assert.That(result.GetOnlyList, Is.EqualTo(sagaData.GetOnlyList));
            Assert.That(result.GetOnlyNested.Quantity, Is.EqualTo(7));
            Assert.That(result.Counts, Is.EqualTo(sagaData.Counts));
            Assert.That(result.NamesById, Is.EqualTo(sagaData.NamesById));
            Assert.That(result.PublicField, Is.EqualTo("field"));
        }
    }

    [Test]
    public void DefaultValueOfAMemberWithAnInitializerIsLost()
    {
        var result = ReadWithReleasedNewtonsoftJson<InitializerSagaData>(Store(new InitializerSagaData { Retries = 0 }));

        Assert.That(result.Retries, Is.EqualTo(3));
    }

    [Test]
    public void RenamedAndNonPublicMembersAreLost()
    {
        var result = ReadWithReleasedNewtonsoftJson<OutsideSubsetSagaData>(Store(new OutsideSubsetSagaData { Renamed = "renamed", NonPublic = "non-public", Retries = 1 }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Renamed, Is.Null);
            Assert.That(result.NonPublic, Is.Null);
            Assert.That(result.Retries, Is.EqualTo(1));
        }
    }

    [Test]
    public void MembersWrittenWithASnakeCaseNamingPolicyAreLost()
    {
        var options = SagaJsonOptions.Create(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });

        var result = ReadWithReleasedNewtonsoftJson<RepresentativeSagaData>(Store(new RepresentativeSagaData { BigNumber = 5, Text = "text" }, options));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.BigNumber, Is.Zero);
            Assert.That(result.Text, Is.EqualTo("text"), "A name that the policy does not change is still read.");
        }
    }

    [Test]
    public void PolymorphicMembersCannotBeRead()
    {
        var json = Store(new PolymorphicMemberSagaData { Shape = new PolymorphicCircle { Radius = 2 } });

        Assert.Throws<SerializationException>(() => ReadWithReleasedNewtonsoftJson<PolymorphicMemberSagaData>(json));
    }

    [Test]
    public void ObjectValuesAreReadAsNewtonsoftJsonTokens()
    {
        var result = ReadWithReleasedNewtonsoftJson<ObjectValuesSagaData>(Store(new ObjectValuesSagaData { Values = new Dictionary<string, object> { ["number"] = 1, ["text"] = "t" } }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Values["number"], Is.EqualTo(1L));
            Assert.That(result.Values["text"], Is.EqualTo("t"));
        }
    }
}
