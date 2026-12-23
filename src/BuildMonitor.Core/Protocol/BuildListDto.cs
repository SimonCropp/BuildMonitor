/// <summary>
/// What list_builds returns: the builds worth a look, and how many passing ones were left out.
/// <para>
/// Every build with every member was 447 thousand characters on an account of 531 pipelines,
/// about 130 thousand tokens for one call, and 528 of the builds had passed. An assistant asking
/// what is building or what broke read through all of them to find three. So a passing build is
/// listed only where a filter names it or includePassing asks for it, and the count says that
/// nothing is missing, only green.
/// </para>
/// </summary>
record BuildListDto(
    // How many passing builds were not listed: none when a filter or includePassing listed them.
    int PassingLeftOut,
    List<BuildRowDto> Builds);
