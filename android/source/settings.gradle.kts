pluginManagement { repositories { google { content { includeGroupByRegex("com\\.android.*"); includeGroupByRegex("com\\.google\\.(android|mlkit|firebase|testing).*"); includeGroupByRegex("androidx.*") } }; mavenCentral(); gradlePluginPortal() } }
dependencyResolutionManagement { repositories { google { content { includeGroupByRegex("com\\.android.*"); includeGroupByRegex("com\\.google\\.(android|mlkit|firebase|testing).*"); includeGroupByRegex("androidx.*") } }; mavenCentral() } }
rootProject.name = "ComicTranslator"
include(":core")
include(":app")
