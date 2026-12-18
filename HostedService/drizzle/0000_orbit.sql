CREATE TABLE orbit_app (id INTEGER PRIMARY KEY CHECK(id=1), sealed TEXT NOT NULL);
--> statement-breakpoint
CREATE TABLE orbit_ticket (digest TEXT PRIMARY KEY, verifier TEXT NOT NULL, sealed TEXT NOT NULL, expires INTEGER NOT NULL);
--> statement-breakpoint
CREATE INDEX orbit_expiration ON orbit_ticket (expires);
--> statement-breakpoint
CREATE TABLE orbit_limits (bucket TEXT PRIMARY KEY, calls INTEGER NOT NULL, expires INTEGER NOT NULL);
--> statement-breakpoint
CREATE INDEX orbit_lifetime ON orbit_limits (expires);
