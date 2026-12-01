import { Avatar } from "antd";
import { AudioLines } from "lucide-react";
import { Button } from "./ui/button";

export function Brand() {
  return (
    <span className="brand">
      <span className="brand-mark">
        <AudioLines size={21} strokeWidth={2.3} />
      </span>
      TeamTrace<span className="brand-period">.</span>
    </span>
  );
}

export function Profile() {
  return (
    <Avatar className="profile-avatar" size={34}>
      LN
    </Avatar>
  );
}

export function IconButton({ label, children, ...props }) {
  return (
    <Button
      variant="ghost"
      size="icon"
      aria-label={label}
      title={label}
      {...props}
    >
      {children}
    </Button>
  );
}
