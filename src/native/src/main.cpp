// moneyflow-native — MONEYflow C++20 fast-path daemon (specs/002-ipc-contract.md).
//
// Environment:
//   MONEYFLOW_SOCKET_PATH            Unix domain socket path   (default /run/moneyflow/native.sock)
//   MONEYFLOW_CONFIG_PATH            universe.json path        (default /config/universe.json)
//   MONEYFLOW_ENGINE_MODE            auto | onnx | mock        (default auto, specs/002 §7)
//   MONEYFLOW_MODEL_PATH             ONNX-FinBERT INT8 model   (default /models/finbert-int8.onnx)
//   MONEYFLOW_VOCAB_PATH             WordPiece vocab.txt       (default /models/vocab.txt)
//   MONEYFLOW_FINBERT_LABELS         logit order               (default positive,negative,neutral)
//   MONEYFLOW_ONNX_INTRA_OP_THREADS  ONNX Runtime threads >= 1 (default 1)

#include <atomic>
#include <csignal>
#include <cstdlib>
#include <cstring>
#include <exception>
#include <iostream>
#include <memory>
#include <string>
#include <utility>

#include "moneyflow/config.hpp"
#include "moneyflow/engine_config.hpp"
#include "moneyflow/engine_factory.hpp"
#include "moneyflow/protocol.hpp"
#include "moneyflow/unix_socket_server.hpp"

namespace {

std::atomic<moneyflow::server::UnixSocketServer*> g_server{nullptr};

extern "C" void on_shutdown_signal(int /*signal*/) {
    if (auto* server = g_server.load()) {
        server->request_stop_from_signal();  // async-signal-safe: write(2) only
    }
}

std::string env_or(const char* name, std::string_view fallback) {
    const char* value = std::getenv(name);
    return (value != nullptr && *value != '\0') ? std::string(value) : std::string(fallback);
}

void install_signal_handlers() {
    struct sigaction action{};
    action.sa_handler = on_shutdown_signal;
    sigemptyset(&action.sa_mask);
    action.sa_flags = 0;  // no SA_RESTART: let poll() return EINTR promptly
    sigaction(SIGINT, &action, nullptr);
    sigaction(SIGTERM, &action, nullptr);

    struct sigaction ignore{};
    ignore.sa_handler = SIG_IGN;
    sigemptyset(&ignore.sa_mask);
    sigaction(SIGPIPE, &ignore, nullptr);
}

void log(std::string_view level, std::string_view message) {
    std::cerr << moneyflow::protocol::format_utc(std::chrono::system_clock::now()) << " [" << level << "] moneyflow-native: " << message
              << std::endl;
}

}  // namespace

int main(int argc, char** argv) {
    if (argc > 1 && (std::strcmp(argv[1], "--version") == 0 || std::strcmp(argv[1], "-v") == 0)) {
        std::cout << "moneyflow-native " << moneyflow::protocol::kEngineVersion << '\n';
        return EXIT_SUCCESS;
    }

    const std::string socketPath = env_or("MONEYFLOW_SOCKET_PATH", moneyflow::server::kDefaultSocketPath);
    const std::string configPath = env_or("MONEYFLOW_CONFIG_PATH", moneyflow::config::kDefaultConfigPath);

    install_signal_handlers();

    try {
        auto selection = moneyflow::engine::create_sentiment_engine(moneyflow::engine::load_engine_settings_from_environment());
        log(selection.ready() ? "INFO" : "ERROR", selection.description);

        moneyflow::protocol::RequestHandler handler(configPath, std::move(selection.engine));
        if (handler.load_initial_config()) {
            log(handler.status() == moneyflow::protocol::EngineStatus::Ready ? "INFO" : "ERROR",
                "universe loaded from " + configPath + " - status " + std::string(moneyflow::protocol::to_string(handler.status())));
        } else {
            log("WARN", "universe config unavailable at " + configPath + " - status DEGRADED (fail-closed, awaiting RELOAD_CONFIG)");
        }

        moneyflow::server::UnixSocketServer server(
            socketPath, [&handler](std::string_view request) { return handler.handle(request); },
            [&handler](std::string_view code, std::string_view message) { return handler.frame_error(code, message); });
        server.start();
        g_server.store(&server);
        log("INFO", "listening on " + socketPath + " (engine " + std::string(moneyflow::protocol::kEngineVersion) + ")");

        server.run();
        g_server.store(nullptr);
        log("INFO", "shutdown complete, socket unlinked");
        return EXIT_SUCCESS;
    } catch (const std::exception& ex) {
        g_server.store(nullptr);
        log("FATAL", ex.what());
        return EXIT_FAILURE;
    }
}
