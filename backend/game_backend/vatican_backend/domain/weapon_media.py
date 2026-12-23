def media_name(definition: dict) -> str:
    """Common weapons retain their original filenames."""
    model = ("sword", "spear", "axe")[definition["ModelIndex"]]
    tier = ("", ".rare", ".epic", ".legendary")[definition["Rarity"]]
    return model + tier
