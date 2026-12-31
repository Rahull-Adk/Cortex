namespace Cortex.Domain.Enums;

public enum CatalogSourceType { RestApi, JsonFeed }
public enum CatalogEntityType { Product, Course, Service, Accommodation, Restaurant, Membership, Article, Event, Person, Other }
public enum CatalogAuthenticationType { None, ApiKey, Bearer }
public enum CatalogPaginationType { None, Page, Cursor }
public enum CatalogSyncTrigger { Initial, Manual, Scheduled }
public enum CatalogSyncStatus { Pending, Running, Completed, Partial, Failed }
