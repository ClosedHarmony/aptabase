import { Button } from "@components/Button";

export function SignInWithOidc() {
  return (
    <Button asChild variant="outline">
      <a href="/api/_auth/oidc" className="w-full">
        Continue with organization login
      </a>
    </Button>
  );
}
