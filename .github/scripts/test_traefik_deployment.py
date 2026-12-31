"""Traefik is an option beside Caddy, so the two must route alike and trust the same proxies."""
import re
import unittest
from pathlib import Path

DEPLOY = Path(__file__).resolve().parents[2] / "deploy"


def read(name):
    return (DEPLOY / name).read_text(encoding="utf-8")


class TraefikDeploymentTests(unittest.TestCase):
    def test_traefik_has_the_address_the_game_trusts(self):
        trusted = re.search(r"&caddy-ip (\S+)", read("docker-compose.prod.yml"))[1]
        self.assertIn(f"ipv4_address: {trusted}\n", read("docker-compose.traefik.yml"))

    def test_both_proxies_trust_the_same_cloudflare_addresses(self):
        def ranges(text):
            return set(re.findall(r"[0-9a-f.:]+/\d+", re.sub(r"https?://\S+", "", text)))

        caddy = ranges(re.search(r"trusted_proxies static((?:.*\\\n)*.*)", read("Caddyfile.cloudflare"))[1])
        self.assertGreater(len(caddy), 20)
        self.assertEqual(caddy, ranges(read("traefik/cloudflare.yml").split("trustedIPs:")[1].split("providers:")[0]))

    def test_socket_paths_reach_the_connection_server(self):
        routes = read("traefik/routes.yml")
        for name in ("Caddyfile", "Caddyfile.cloudflare"):
            for path in ("/ws", "/ws/", "/telnet"):
                with self.subTest(caddyfile=name, path=path):
                    self.assertRegex(read(name), rf"path .*{path}")
                    self.assertIn(f"`{path}`", routes)

    def test_each_web_edge_has_its_configuration(self):
        prod = read("docker-compose.prod.yml")
        for edge in ("direct", "cloudflare"):
            with self.subTest(edge=edge):
                self.assertIn(f":/etc/caddy/{edge}:ro", prod)
                self.assertTrue((DEPLOY / "traefik" / f"{edge}.yml").is_file())


if __name__ == "__main__":
    unittest.main()
