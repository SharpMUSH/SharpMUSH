using Mediator;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.IdSets;

namespace SharpMUSH.Library.Queries.Database;

/// <summary>Reads and compares id sets. Not cached: a read mark moves with every post read, and a block costs less than a cache round trip.</summary>
public record ScanIdSetsQuery(IdSetScan Scan) : IQuery<IdSetScanResult>;

/// <summary>The id sets <paramref name="Holder"/> has. Not cached, as <see cref="ScanIdSetsQuery"/>.</summary>
public record GetIdSetsQuery(DBRef Holder) : IQuery<IReadOnlyList<IdSetSummary>>;

/// <summary>What the set name <paramref name="Name"/> is defined as. Not cached, as <see cref="ScanIdSetsQuery"/>.</summary>
public record GetIdSetDefinitionQuery(string Name) : IQuery<Found<IdSetDefinition>>;

/// <summary>Every set name the game has defined. Not cached, as <see cref="ScanIdSetsQuery"/>.</summary>
public record GetIdSetDefinitionsQuery : IQuery<IReadOnlyList<IdSetDefinition>>;
