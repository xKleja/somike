# The application logic behind somike_engine.dll, shared with the unit tests.
include(FetchContent)

# Pinned release + hash: reproducible and tamper-evident.
FetchContent_Declare(nlohmann_json
    URL https://github.com/nlohmann/json/releases/download/v3.12.0/json.tar.xz
    URL_HASH SHA256=42F6E95CAD6EC532FD372391373363B62A14AF6D771056DBFC86160E6DFFF7AA
    DOWNLOAD_EXTRACT_TIMESTAMP TRUE
    SYSTEM
)
FetchContent_MakeAvailable(nlohmann_json)

add_library(somike_app_core STATIC
    app_controller.cpp
    app_controller.h
    app_state.cpp
    app_state.h
    http_client.cpp
    http_client.h
    icon_cache.cpp
    icon_cache.h
    json_util.cpp
    json_util.h
    sound_catalog.cpp
    sound_catalog.h
    soundboard.cpp
    soundboard.h
    soundboard_bridge.cpp
    soundboard_bridge.h
    soundboard_library.cpp
    soundboard_library.h
    task_runner.cpp
    task_runner.h
    voice_controller.cpp
    voice_controller.h
)
target_include_directories(somike_app_core PUBLIC ${CMAKE_CURRENT_SOURCE_DIR})
target_link_libraries(somike_app_core
    PUBLIC
        somike::core
        nlohmann_json::nlohmann_json
    PRIVATE
        somike::version
        crypt32
        ole32
        shell32
        shlwapi
        user32
        windowscodecs
        winhttp
)
somike_configure_target(somike_app_core)
