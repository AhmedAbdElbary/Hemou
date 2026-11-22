namespace Hemou.Domain.Knowledge.Intelligence;

public sealed record ClassifierRule(
    string Kind,
    string Pattern,
    double Weight = 1.0);
