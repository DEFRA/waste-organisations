namespace Defra.WasteOrganisations.Testing;

public static class Endpoints
{
    public static class Health
    {
        public static string Ready() => "health";

        public static string All() => "health/all";
    }

    public static class OpenApi
    {
        public const string V1 = "openapi/v1.json";

        public const string V2 = "openapi/v2.json";
    }

    public static class Organisations
    {
        private static string Root => "organisations";

        public static string Get(string id) => $"{Root}/{id}";

        public static string Get(Guid id) => Get(id.ToString());

        public static string Search(EndpointQuery? query = null) => $"{Root}{query}";

        public static string Post() => Root;

        public static string BulkGet() => $"{Root}/bulk-get";

        public static string Put(string id) => Get(id);

        public static string Put(Guid id) => Put(id.ToString());

        private static string RegistrationsGet(string id) => $"{Get(id)}/registrations";

        public static string RegistrationsPut(string id, string type, string registrationYear) =>
            $"{RegistrationsGet(id)}/{type}-{registrationYear}";

        public static string RegistrationsPut(Guid id, string type, string registrationYear) =>
            RegistrationsPut(id.ToString(), type, registrationYear);

        public static string RegistrationsDelete(string id, string type, string registrationYear) =>
            RegistrationsPut(id, type, registrationYear);

        public static string RegistrationsDelete(Guid id, string type, string registrationYear) =>
            RegistrationsPut(id, type, registrationYear);

        public static string SubsidiariesPost(string id, string service) => $"{Get(id)}/subsidiaries/{service}";

        public static string SubsidiariesGet(string id, string service) => SubsidiariesPost(id, service);
    }

    public static class ComplianceSchemes
    {
        public static string Post() => "compliance-schemes";
    }
}
