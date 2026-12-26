# somike_engine.dll - the audio engine behind the WinUI app (src/ui). The C ABI
# is somike_engine.h, the messages are described in docs/engine-contract.md.
#
# MODULE (not SHARED): loaded at run time, nothing links against it.
add_library(somike_engine MODULE
    engine_session.cpp
    engine_session.h
    engine_test_hook.h
    engine_thread.cpp
    engine_thread.h
    exports.cpp
    somike_engine.def
    somike_engine.h
    somike_engine.rc
)
set_target_properties(somike_engine PROPERTIES PREFIX "" OUTPUT_NAME somike_engine)
target_link_libraries(somike_engine PRIVATE
    somike_app_core
    somike::version
    ole32
    shell32
    user32
)
somike_configure_target(somike_engine)
somike_delay_load_media_foundation(somike_engine)

# Setup runs somike-apoctl.exe, which installs somike_apo.dll; both must sit
# next to the engine.
add_dependencies(somike_engine somike_apo somike_apoctl)
