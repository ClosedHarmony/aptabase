import { IconAlertTriangle, IconArrowLeft, IconRefresh } from "@tabler/icons-react";
import { isRouteErrorResponse, Link, useRouteError } from "react-router-dom";
import { Button } from "./Button";

function details(error: unknown) {
  if (isRouteErrorResponse(error) && error.status === 404) {
    return { status: 404, title: "Page not found", message: "The page you requested does not exist or has moved." };
  }
  if (isRouteErrorResponse(error)) {
    return { status: error.status, title: "Page could not be loaded", message: "A problem occurred while loading this page." };
  }
  return { status: 500, title: "Something went wrong", message: "A problem occurred while loading this page." };
}

export function RouteErrorPage() {
  const error = details(useRouteError());

  return (
    <main className="min-h-screen bg-muted flex items-center justify-center px-6 py-16">
      <div className="w-full max-w-lg rounded-lg border bg-background p-8 text-center shadow-sm">
        <IconAlertTriangle className="mx-auto h-10 w-10 text-destructive" />
        <p className="mt-4 text-sm font-medium text-muted-foreground">Error {error.status}</p>
        <h1 className="mt-2 text-2xl font-medium">{error.title}</h1>
        <p className="mt-3 text-muted-foreground">{error.message}</p>
        <div className="mt-6 flex justify-center gap-3">
          <Button variant="outline" onClick={() => window.location.reload()}>
            <IconRefresh className="mr-2 h-4 w-4" />
            Refresh
          </Button>
          <Button asChild>
            <Link to="/">
              <IconArrowLeft className="mr-2 h-4 w-4" />
              Go home
            </Link>
          </Button>
        </div>
      </div>
    </main>
  );
}
