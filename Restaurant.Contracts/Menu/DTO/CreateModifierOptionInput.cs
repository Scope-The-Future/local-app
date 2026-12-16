using System;
using System.Collections.Generic;
using System.Text;

namespace Restaurant.Contracts.Menu.DTO;

public sealed record CreateModifierOptionInput(
    string Name,
    decimal PriceDelta,
    IReadOnlyList<string> AddsAllergens);
