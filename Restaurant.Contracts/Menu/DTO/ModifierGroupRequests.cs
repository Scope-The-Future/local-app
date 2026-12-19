using System;
using System.Collections.Generic;
using System.Text;

namespace Restaurant.Contracts.Menu.DTO;

public sealed record CreateModifierGroupRequest(
    Guid OperationId,
    string Name,
    int MinSelect,
    int MaxSelect,
    IReadOnlyList<CreateModifierOptionInput>? Options = null);

