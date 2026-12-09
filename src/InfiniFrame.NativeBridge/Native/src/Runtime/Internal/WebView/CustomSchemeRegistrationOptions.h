#pragma once

#include <simdjson.h>

#include <string>
#include <string_view>
#include <unordered_map>
#include <vector>

namespace infiniframe {
    struct CustomSchemeRegistrationOptions {
        bool HasAuthorityComponent = false;
        bool TreatAsSecure = false;
        bool EnableCors = false;
        std::vector<std::string> AllowedOrigins;
    };

    inline std::unordered_map<std::string, CustomSchemeRegistrationOptions>
    ParseCustomSchemeRegistrationOptions(std::string_view json) {
        std::unordered_map<std::string, CustomSchemeRegistrationOptions> result;
        if (json.empty())
            return result;

        try {
            simdjson::dom::parser parser;
            simdjson::padded_string padded(json);
            simdjson::dom::element root = parser.parse(padded);
            simdjson::dom::object schemes;
            if (root.get_object().get(schemes) != simdjson::SUCCESS)
                return result;

            for (const auto& entry : schemes) {
                simdjson::dom::object config;
                if (entry.value.get_object().get(config) != simdjson::SUCCESS)
                    continue;

                CustomSchemeRegistrationOptions options;
                bool flag = false;
                if (config["HasAuthorityComponent"].get_bool().get(flag) == simdjson::SUCCESS)
                    options.HasAuthorityComponent = flag;
                if (config["TreatAsSecure"].get_bool().get(flag) == simdjson::SUCCESS)
                    options.TreatAsSecure = flag;
                if (config["EnableCors"].get_bool().get(flag) == simdjson::SUCCESS)
                    options.EnableCors = flag;

                simdjson::dom::array allowedOrigins;
                if (config["AllowedOrigins"].get_array().get(allowedOrigins) == simdjson::SUCCESS) {
                    for (const simdjson::dom::element originElement : allowedOrigins) {
                        std::string_view origin;
                        if (originElement.get_string().get(origin) == simdjson::SUCCESS)
                            options.AllowedOrigins.emplace_back(origin);
                    }
                }

                result.emplace(std::string(entry.key), std::move(options));
            }
        }
        catch (const simdjson::simdjson_error&) {
            return {};
        }

        return result;
    }
}
